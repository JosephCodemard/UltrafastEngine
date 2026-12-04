using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using UltrafastEngine.Zemax;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Zemax plugin: export and replay")]
    public class ZemaxTests
    {
        private static ZemaxSample SampleFake(IOpticStudio os, ExportConfig cfg)
        {
            return Sampler.Sample(os, new SamplerOptions
            {
                WavelengthsUm = cfg.SampleWavelengthsUm(), CarrierUm = cfg.CarrierUm(), BatchSize = cfg.BatchSize,
                BeamWaist = cfg.BeamWaistM / os.LensUnitToMeters, BeamWaistToSurface1 = cfg.BeamWaistToSurface1M / os.LensUnitToMeters, BeamM2 = cfg.BeamM2,
                Log = _ => { }
            });
        }

        private static ExportConfig Cfg(string json) => ExportConfig.FromJson(JsonValue.Parse(json).AsObject());

        [Test(Reference = "Treacy, IEEE JQE 5, 454 (1969)", Tolerance = "0.5 %")]
        public void Treacy_GroupPathMatchesTreacyAndBeatsPhasePath()
        {
            var os = new FakeOpticStudio("treacy", 100);
            var cfg = Cfg("{ 'sampling': {'minWavelengthM': 0.98e-6, 'maxWavelengthM': 1.18e-6, 'count': 40, 'carrierWavelengthM': 1.03e-6}, 'beam': {'waistRadiusM': 2e-3} }".Replace('\'', '"'));
            var sample = SampleFake(os, cfg);
            Assert.True(os.OperandCalls > 0, "geometry read through merit-function operands");
            var sys = SystemBuilder.Build(sample, cfg);
            var r = Go(sys, Spec(Gauss(1.03e-6, 300e-15, 1e-9), O("physics", O("absoluteIndex", false))));
            double w0 = r.Compiled.Grid.OmegaCenter, lam = 2 * Math.PI * C / w0;
            double treacy = GratingPairTerm.TreacyGdd(lam, 1200e3, 40 * Math.PI / 180, 0.1, -1);
            var fs = Materials.MaterialLibrary.BuiltIn("FusedSilica");
            double slab = new BulkTerm(new Materials.Material { Name = "fs", Index = new Materials.SellmeierIndex(new[] { 0.6961663, 0.4079426, 0.8974794 }, new[] { 0.0684043 * 0.0684043, 0.1162414 * 0.1162414, 9.896161 * 9.896161 }) }, 0.01).DispersionAt(w0).GddS2;
            Assert.Close(treacy + slab, r.FinalSystem.GddS2, 0.005, 0, "group-path GDD = Treacy + slab");
            double phasePathGdd = sys.Source.GetObject("dispersionSummary").GetDouble("phasePathGddS2", 0);
            Assert.Greater(phasePathGdd, 0, "the grating-blind phase-path model gets the wrong sign");
            Assert.True(sys.Elements.Any(e => e.Type == "interface" && e.Json.GetString("mode") == "diffract"), "gratings exported as diffracting interfaces");
            Assert.True(sys.Elements.Any(e => e.Id.StartsWith("vignette")), "vignetted wavelengths exported");
        }

        [Test]
        public void Mpc_PassesBeamsMirrorsAndCoatings()
        {
            var os = new FakeOpticStudio("mpc");
            var cfg = Cfg(@"{ ""sampling"": {""minWavelengthM"": 0.99e-6, ""maxWavelengthM"": 1.07e-6, ""count"": 16, ""carrierWavelengthM"": 1.03e-6},
                ""beam"": {""waistRadiusM"": 0.2e-3},
                ""media"": [ {""matchMaterial"": ""ARGON"", ""material"": ""Ar1bar"", ""nonlinear"": true, ""definition"": {""gas"": {""species"": ""Ar"", ""pressureBar"": 1.0}}} ],
                ""coatings"": [ {""matchComment"": ""MPC_MIRROR"", ""coating"": {""kind"": ""gdd"", ""R"": 0.999, ""gddS2"": -150e-30}} ] }");
            var sample = SampleFake(os, cfg);
            var sys = SystemBuilder.Build(sample, cfg);
            var passes = sys.Elements.Where(e => e.Type == "bulk").ToList();
            var mirrors = sys.Elements.Where(e => e.Type == "interface" && e.Json.GetString("mode") == "reflect").ToList();
            Assert.Equal(9, passes.Count, "passes (entrance + 8 mirror-to-mirror/exit)");
            Assert.Equal(8, mirrors.Count, "mirror interfaces");
            Assert.True(mirrors.All(m => m.Json.GetString("coating") == "rule1"), "MPC mirror coating rule applied");
            Assert.True(sys.Materials.Has("Ar1bar"), "gas definition exported");
            var beam = passes[1].Json.GetObject("beam");
            Assert.Close(0.2e-3, beam.GetDoubleArray("radiusM").Min(), 0.01, 0, "waist reconstructed mid-pass from GBPS/GBPW");
            var run = Spec(Gauss(1.03e-6, 200e-15, 2e-4), O("physics", O("raman", false)));
            var r = Go(sys, run);
            var passRecs = r.Records.Where(x => x.Type == "bulk").ToList();
            Assert.Equal(9, passRecs.Count, "nonlinear passes executed");
            Assert.True(passRecs.All(p => p.BIntegralRad > 0), "every pass is nonlinear");
            Assert.Close(passRecs[1].BIntegralRad, passRecs[2].BIntegralRad, 0.05, 0, "identical full passes give similar B");
            Assert.Close(8 * -150e-30, r.Records.Where(x => x.Type == "interface").Sum(x => x.Own.GddS2), 1e-6, 0, "coating GDD per bounce");
            Assert.Greater(RmsSpectralWidth(r.Output), 1.5 * RmsSpectralWidth(r.Input), "spectral broadening in the cell");
        }

        [Test]
        public void Slab_InterfacesAoiCoatingAndFresnel()
        {
            var os = new FakeOpticStudio("slab");
            var cfg = Cfg(@"{ ""sampling"": {""minWavelengthM"": 1.0e-6, ""maxWavelengthM"": 1.06e-6, ""count"": 12, ""carrierWavelengthM"": 1.03e-6},
                ""coatings"": [ {""matchCoating"": ""AR1030"", ""coating"": {""kind"": ""ar"", ""R"": 0.002}} ] }");
            var sys = SystemBuilder.Build(SampleFake(os, cfg), cfg);
            var ifs = sys.Elements.Where(e => e.Type == "interface").ToList();
            Assert.Equal(2, ifs.Count, "front and back surface");
            Assert.Close(10 * Math.PI / 180, ifs[0].Json.GetDoubleArray("aoiRad")[5], 1e-9, 0, "angle of incidence from RAID");
            Assert.Equal("rule1", ifs[0].Json.GetString("coating"), "AR coating matched by Zemax coating name");
            var r = Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", 1.03e-6, "durationFwhmS", 200e-15, "energyJ", 1e-9, "polarization", "45")));
            double n = FakeOpticStudio.SilicaIndex(1.03), ti = 10 * Math.PI / 180, tt = Math.Asin(Math.Sin(ti) / n);
            double rs = Math.Pow(Math.Sin(ti - tt) / Math.Sin(ti + tt), 2), rp = Math.Pow(Math.Tan(ti - tt) / Math.Tan(ti + tt), 2);
            double expected = 0.998 * (1 - 0.5 * (rs + rp));
            Assert.Close(expected, r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ(), 2e-4, 0, "AR front + Fresnel back");
        }

        [Test]
        public void RecordReplay_ReproducesTheSampleExactly()
        {
            var cfg = Cfg(@"{ ""sampling"": {""minWavelengthM"": 0.98e-6, ""maxWavelengthM"": 1.08e-6, ""count"": 30, ""carrierWavelengthM"": 1.03e-6}, ""beam"": {""waistRadiusM"": 2e-3} }");
            var rec = new RecordingOpticStudio(new FakeOpticStudio("treacy"));
            var a = SampleFake(rec, cfg);
            string path = Path.Combine(Path.GetTempPath(), "uf_session_" + Guid.NewGuid().ToString("N") + ".json");
            rec.Save(path);
            var b = SampleFake(new ReplayOpticStudio(path), cfg);
            File.Delete(path);
            a.Created = b.Created = "x";
            Assert.Equal(a.ToJson().ToJson(false), b.ToJson().ToJson(false), "replayed sample");
            string sp = Path.Combine(Path.GetTempPath(), "uf_sample_" + Guid.NewGuid().ToString("N") + ".json");
            a.Save(sp);
            var c = ZemaxSample.Load(sp);
            File.Delete(sp);
            Assert.Equal(SystemBuilder.Build(a, cfg).Elements.Count, SystemBuilder.Build(c, cfg).Elements.Count, "rebuilt from a saved sample");
        }

        [Test]
        public void GaussianBeamProfile_ReconstructsAWaistInsideTheGap()
        {
            double lam = 1.03e-6, w0 = 100e-6, zr = Math.PI * w0 * w0 / lam, L = 0.5, zw = 0.2;
            Func<double, double> w = z => w0 * Math.Sqrt(1 + Math.Pow((z - zw) / zr, 2));
            var p = GaussianBeamProfile.Build(L, w(0), w(L), w0, 1.0, 1.0, lam);
            Assert.True(p.Method.StartsWith("GBPS+GBPW"), "analytic reconstruction used");
            Assert.Close(zw, p.WaistPositionM, 1e-6, 0, "waist position");
            Assert.Close(w(0.37), p.RadiusAt(0.37), 1e-6, 0, "radius inside the gap");
        }

        // ------------------------------------------------------------------------------------------ Zernike (WP Z2)

        private const string ZernikeCfg = @"{ ""sampling"": {""minWavelengthM"": 0.98e-6, ""maxWavelengthM"": 1.08e-6, ""count"": 16, ""carrierWavelengthM"": 1.03e-6}, ""zernike"": {""maxTerm"": 15 ZEXTRA} }";

        private static (SystemDescription Sys, ZemaxSample Sample, FakeOpticStudio Os) ZernikeExportOf(double[] nollWaves, string extra = "")
        {
            var os = new FakeOpticStudio("slab") { ZernikeNollWaves = nollWaves, EntrancePupilRadius = 5.0 };
            var cfg = Cfg(ZernikeCfg.Replace("ZEXTRA", extra));
            var sample = Sampler.Sample(os, cfg.ToSamplerOptions(os, _ => { }));
            return (SystemBuilder.Build(sample, cfg), sample, os);
        }

        [Test(Reference = "Noll, J. Opt. Soc. Am. 66, 207 (1976): Z4 = sqrt(3) (2 rho^2 - 1), Z6 = sqrt(6) rho^2 cos 2 theta", Tolerance = "1e-12")]
        public void Zernike_DefocusAndAstigmatismGiveTheAnalyticPhaseAtPupilPoints()
        {
            // OpticStudio (fake): piston 0.3, defocus Z4 = 0.25, astigmatism Z6 = -0.1 waves at the carrier over a 5 mm entrance pupil
            var (sys, sample, os) = ZernikeExportOf(new[] { 0.3, 0, 0, 0.25, 0, -0.1 });
            Assert.Equal(1, os.ZernikeCalls, "one Zernike read");
            Assert.Close(1.03, sample.Zernike.WavelengthUm, 0, 1e-15, "read at the carrier");
            Assert.Equal(15, sample.Zernike.NollWaves.Length, "Z1..maxTerm");
            var el = sys.Elements.Last();
            Assert.Equal("wavefront", el.Type, "the wavefront element is last (position end)");
            Assert.Close(5e-3, el.Json.GetDouble("radiusM", 0), 1e-15, 0, "radiusM = entrance pupil radius in metres");
            Assert.Close(1.03e-6, el.Json.GetDouble("referenceWavelengthM", 0), 1e-15, 0, "coefficients in waves at the carrier");
            Assert.Close(0, el.Json.GetDoubleArray("zernikeNollWaves")[0], 0, 0, "piston removed");
            // through the engine: the compiled element's optical path at pupil points against the analytic Zernike polynomials
            var r = Go(sys, Spec(Gauss(1.03e-6, 300e-15, 1e-9)));
            var ab = r.Compiled.Elements.Select(e => e.Active).OfType<Optics.SurfaceOpticsElement>().Single().Aberration;
            double lam = 1.03e-6, R = 5e-3;
            foreach (var (x, y) in new[] { (0.0, 0.0), (R, 0.0), (0.0, R), (3e-3, -2e-3), (-1.2e-3, 4.1e-3), (2.5e-3, 2.5e-3) })
            {
                double rho = Math.Sqrt(x * x + y * y) / R, th = Math.Atan2(y, x);
                double opticStudioWaves = 0.25 * Math.Sqrt(3) * (2 * rho * rho - 1) - 0.1 * Math.Sqrt(6) * rho * rho * Math.Cos(2 * th);
                double expected = -opticStudioWaves * lam; // engine W = opdSign (-1) x OpticStudio OPD
                Assert.Close(expected, ab.Opd(x, y, false), 1e-12, 1e-12 * lam, "W at (" + x + ", " + y + ")");
            }
        }

        [Test]
        public void Zernike_ExportOptionsSignPositionTiltAndRadius()
        {
            var (sys, _, _) = ZernikeExportOf(new[] { 0.3, 0.05, -0.02, 0.25 }, @", ""position"": ""start"", ""opdSign"": 1, ""removeTilt"": true, ""radiusM"": 2e-3");
            var el = sys.Elements[0];
            Assert.Equal("wavefront", el.Type, "position start");
            var z = el.Json.GetDoubleArray("zernikeNollWaves");
            Assert.Close(0.25, z[3], 0, 0, "opdSign +1 keeps the sign");
            Assert.Close(0, z[1] * z[1] + z[2] * z[2], 0, 0, "tilt removed");
            Assert.Close(2e-3, el.Json.GetDouble("radiusM", 0), 0, 0, "explicit radiusM");
            Assert.Throws<JsonException>(() => Cfg(@"{ ""zernike"": {""sampling"": 100} }"), "sampling must be a power of two from 32");
            Assert.Throws<JsonException>(() => Cfg(@"{ ""zernike"": {""opdSign"": 2} }"), "opdSign must be +1 or -1");
            // a failed read is a warning, not an error, and nothing is exported
            var os = new FakeOpticStudio("slab");
            var cfg = Cfg(ZernikeCfg.Replace("ZEXTRA", ""));
            var sample = Sampler.Sample(os, cfg.ToSamplerOptions(os, _ => { }));
            Assert.True(sample.Zernike == null && sample.Warnings.Any(w => w.Contains("Zernike")), "failed read warns");
            Assert.True(SystemBuilder.Build(sample, cfg).Elements.All(e => e.Type != "wavefront"), "no wavefront element");
        }

        [Test]
        public void Zernike_RecordReplayAndSavedSampleKeepTheCoefficients()
        {
            var cfg = Cfg(ZernikeCfg.Replace("ZEXTRA", ""));
            var rec = new RecordingOpticStudio(new FakeOpticStudio("slab") { ZernikeNollWaves = new[] { 0, 0, 0, 0.1, 0.02, 0, 0, 0.03 } });
            var a = Sampler.Sample(rec, cfg.ToSamplerOptions(rec, _ => { }));
            string path = Path.Combine(Path.GetTempPath(), "uf_session_" + Guid.NewGuid().ToString("N") + ".json");
            rec.Save(path);
            var b = Sampler.Sample(new ReplayOpticStudio(path), cfg.ToSamplerOptions(rec, _ => { }));
            File.Delete(path);
            a.Created = b.Created = "x";
            Assert.Equal(a.ToJson().ToJson(false), b.ToJson().ToJson(false), "replayed sample with Zernike");
            var c = ZemaxSample.FromJson(JsonValue.Parse(a.ToJson().ToJson(false)).AsObject());
            Assert.Close(0.03, c.Zernike.NollWaves[7], 0, 0, "Z8 survives the sample file");
            Assert.Close(5.0, c.Zernike.EntrancePupilRadius, 0, 0, "pupil radius survives the sample file");
        }

        // ------------------------------------------------------------------------------------------ paraxial ABCD (WP Z3)

        private const string ParaxialCfg = @"{ ""sampling"": {""minWavelengthM"": 0.98e-6, ""maxWavelengthM"": 1.08e-6, ""count"": 8, ""carrierWavelengthM"": 1.03e-6}, ""paraxial"": PEXTRA }";

        [Test(Reference = "thick lens ray matrix (Siegman, Lasers, ch. 15; Hecht, Optics, 6.1): M = R2 T(t) R1 with R_i = [[1, 0], [-P_i, 1]], T = [[1, t / n], [0, 1]]", Tolerance = "1e-12")]
        public void Paraxial_ThickLensMatrixFromOperandsEqualsTheClosedForm()
        {
            var os = new FakeOpticStudio("lens");
            var cfg = Cfg(ParaxialCfg.Replace("PEXTRA", "true"));
            var sample = Sampler.Sample(os, cfg.ToSamplerOptions(os, _ => { }));
            Assert.True(sample.Paraxial != null && sample.Warnings.Count == 0, "paraxial rays read, no warning");
            double n = FakeOpticStudio.SilicaIndex(1.03), R1 = 50e-3, R2 = -60e-3, t = 8e-3;
            double P1 = (n - 1) / R1, P2 = -(n - 1) / R2;
            double A = 1 - P1 * t / n, B = t / n, Cc = -P1 - P2 + P1 * P2 * t / n, D = 1 - P2 * t / n;
            foreach (var axis in new[] { "x", "y" })
            {
                var m = sample.Paraxial.Matrix(axis, 2, 3);
                Assert.Close(A, m.A, 1e-12, 1e-14, axis + " A");
                Assert.Close(B, m.B, 1e-12, 1e-16, axis + " B (m)");
                Assert.Close(Cc, m.C, 1e-12, 1e-12, axis + " C (1/m)");
                Assert.Close(D, m.D, 1e-12, 1e-14, axis + " D");
                Assert.Close(1, m.Determinant, 1e-12, 0, axis + " determinant (same medium on both sides)");
            }
            // lensmaker's equation with thickness: 1 / f = (n - 1) [1 / R1 - 1 / R2 + (n - 1) t / (n R1 R2)]
            double f = 1 / ((n - 1) * (1 / R1 - 1 / R2 + (n - 1) * t / (n * R1 * R2)));
            Assert.Close(f, sample.Paraxial.Matrix("y", 2, 3).EffectiveFocalLengthM, 1e-12, 0, "effective focal length");
            // the rear focal point is the image plane (40 mm behind the back vertex is not the focus: the back focal distance is -A / C)
            double bfl = sample.Paraxial.Matrix("y", 2, 3).BackFocalDistanceM;
            Assert.Close(f * (1 - P1 * t / n), bfl, 1e-12, 0, "back focal distance f (1 - P1 t / n)");
            // composing the matrices of the two surfaces gives the same lens (surface 2 alone, the glass gap, surface 3 alone)
            var m2 = sample.Paraxial.Matrix("x", 2, 2);
            Assert.Close(-P1, m2.C, 1e-12, 1e-12, "front surface alone: C = -(n - 1) / R1");
            var whole = sample.Paraxial.Matrix("x", 2, 3);
            var composed = m2.Then(new Abcd(1, t / n, 0, 1)).Then(sample.Paraxial.Matrix("x", 3, 3)); // surface 2, the 8 mm glass gap, surface 3
            Assert.Close(whole.C, composed.C, 1e-12, 1e-12, "matrices compose through the gap");
            Assert.Close(whole.A, composed.A, 1e-12, 1e-14, "A composes through the gap");
            Assert.True(os.OperandCalls > 0 && sample.Paraxial.Field == 1, "read through operands");
        }

        [Test]
        public void Paraxial_ExportNoteSampleFileRecordReplayAndErrors()
        {
            var cfg = Cfg(ParaxialCfg.Replace("PEXTRA", @"{ ""field"": 0.5 }"));
            var rec = new RecordingOpticStudio(new FakeOpticStudio("lens"));
            var a = Sampler.Sample(rec, cfg.ToSamplerOptions(rec, _ => { }));
            var notes = new System.Collections.Generic.List<string>();
            SystemBuilder.Build(a, cfg, notes);
            Assert.True(notes.Any(x => x.StartsWith("paraxial ABCD") && x.Contains("f = ")), "the export notes carry the matrix and focal length");
            string path = Path.Combine(Path.GetTempPath(), "uf_session_" + Guid.NewGuid().ToString("N") + ".json");
            rec.Save(path);
            var b = Sampler.Sample(new ReplayOpticStudio(path), cfg.ToSamplerOptions(rec, _ => { }));
            File.Delete(path);
            a.Created = b.Created = "x";
            Assert.Equal(a.ToJson().ToJson(false), b.ToJson().ToJson(false), "replayed sample with paraxial rays");
            var c = ZemaxSample.FromJson(JsonValue.Parse(a.ToJson().ToJson(false)).AsObject());
            Assert.Close(a.Paraxial.Matrix("y", 2, 3).C, c.Paraxial.Matrix("y", 2, 3).C, 1e-15, 0, "sample file keeps the rays");
            Assert.Close(0.5, c.Paraxial.Field, 0, 0, "field survives");
            // the matrix does not depend on which field point is used for the chief ray
            var full = Sampler.Sample(new FakeOpticStudio("lens"), Cfg(ParaxialCfg.Replace("PEXTRA", "true")).ToSamplerOptions(new FakeOpticStudio("lens"), _ => { }));
            Assert.Close(full.Paraxial.Matrix("y", 2, 3).A, a.Paraxial.Matrix("y", 2, 3).A, 1e-12, 1e-14, "A independent of the chief ray's field");
            Assert.Throws<ArgumentException>(() => a.Paraxial.Matrix("y", 1, 3), "surface 1 has no ray before it");
            Assert.Throws<ArgumentException>(() => a.Paraxial.Matrix("z", 2, 3), "bad axis");
            Assert.Throws<JsonException>(() => Cfg(@"{ ""paraxial"": {""field"": 0} }"), "field must be nonzero");
            // a system without paraxial operands (the fake's slab) warns and exports nothing
            var os = new FakeOpticStudio("slab");
            var s2 = Sampler.Sample(os, Cfg(ParaxialCfg.Replace("PEXTRA", "true")).ToSamplerOptions(os, _ => { }));
            Assert.True(s2.Paraxial == null && s2.Warnings.Any(w => w.Contains("paraxial")), "failed read warns");
            // zero field: the two rays are the same ray, which is said
            var os0 = new FakeOpticStudio("lens") { FieldAngleRad = 0 };
            var s3 = Sampler.Sample(os0, Cfg(ParaxialCfg.Replace("PEXTRA", "true")).ToSamplerOptions(os0, _ => { }));
            Assert.Throws<InvalidOperationException>(() => s3.Paraxial.Matrix("y", 2, 3), "dependent rays");
        }

        // ---------------------------------------------------------------- WP Z4: prism pair and Martinez stretcher as dispersive stages
        private const double CLight = 299792458.0;

        /// <summary>Single-pass phase path P = L cos(beta) of two identical prisms at Brewster incidence and minimum deviation for 0.8 um,
        /// L the tip-to-tip distance (m), the beam through both apexes at 0.8 um; beta(lambda) is the angle of the ray after the first
        /// prism to the carrier ray, from Snell's law in closed form (Fork, Martinez, Gordon, Opt. Lett. 9, 150 (1984)). lambda in um.</summary>
        private static double PrismPairPath(double um, double lengthM)
        {
            double nB = FakeOpticStudio.SilicaIndex(FakeOpticStudio.PrismCarrierUm), apex = 2 * Math.Atan(1 / nB), thB = Math.Atan(nB);
            Func<double, double> dev = l => { double n = FakeOpticStudio.SilicaIndex(l); return thB + Math.Asin(n * Math.Sin(apex - Math.Asin(Math.Sin(thB) / n))) - apex; };
            double beta = dev(um) - dev(FakeOpticStudio.PrismCarrierUm);
            return lengthM * Math.Cos(beta);
        }

        /// <summary>Central finite derivative of order 1, 2 or 3 of f at x (7-point stencils, error O(h^4)).</summary>
        private static double Deriv(Func<double, double> f, double x, double h, int order)
        {
            double[] c1 = { -1.0 / 60, 3.0 / 20, -3.0 / 4, 0, 3.0 / 4, -3.0 / 20, 1.0 / 60 };
            double[] c2 = { 1.0 / 90, -3.0 / 20, 3.0 / 2, -49.0 / 18, 3.0 / 2, -3.0 / 20, 1.0 / 90 };
            double[] c3 = { 1.0 / 8, -1.0, 13.0 / 8, 0, -13.0 / 8, 1.0, -1.0 / 8 };
            var c = order == 1 ? c1 : order == 2 ? c2 : c3;
            double sum = 0;
            for (int k = -3; k <= 3; k++) sum += c[k + 3] * f(x + k * h);
            return sum / Math.Pow(h, order);
        }

        private static ZemaxSample SampleStage(string kind, double separationMm, string band, string stages, out ExportConfig cfg)
        {
            var os = new FakeOpticStudio(kind, separationMm);
            cfg = Cfg(("{ 'sampling': " + band + ", 'beam': {'waistRadiusM': 2e-3}, 'stages': " + stages + " }").Replace('\'', '"'));
            return SampleFake(os, cfg);
        }

        private const string PrismBand = "{'minWavelengthM': 0.77e-6, 'maxWavelengthM': 0.83e-6, 'count': 40, 'carrierWavelengthM': 0.8e-6}";
        private const string MartinezBand = "{'minWavelengthM': 1.015e-6, 'maxWavelengthM': 1.045e-6, 'count': 40, 'carrierWavelengthM': 1.03e-6}";

        [Test(Reference = "Fork, Martinez, Gordon, Opt. Lett. 9, 150 (1984): prism-pair phase path P = L cos(beta); GDD = lambda^3 P'' / (2 pi c^2), TOD = -lambda^4 (3 P'' + lambda P''') / (4 pi^2 c^3)", Tolerance = "GDD 1e-4, TOD 1e-3")]
        public void Stage_PrismPairGddAndTodEqualTheForkPathFormula()
        {
            const double L = 500; // mm tip to tip
            var sample = SampleStage("prisms", L, PrismBand, "[ {'id': 'prisms', 'fromSurface': 2, 'toSurface': 6, 'fitDegree': 5} ]", out var cfg);
            var res = DispersionStages.Analyse(sample, cfg.Stages[0]);
            double lam = 0.8e-6, Lm = L * 1e-3;
            Func<double, double> P = um => PrismPairPath(um, Lm);
            double p2 = Deriv(P, 0.8, 0.01, 2) * 1e12, p3 = Deriv(P, 0.8, 0.01, 3) * 1e18; // per m^2, per m^3
            double gdd = lam * lam * lam * p2 / (2 * Math.PI * CLight * CLight);
            double tod = -Math.Pow(lam, 4) * (3 * p2 + lam * p3) / (4 * Math.PI * Math.PI * Math.Pow(CLight, 3));
            Assert.Close(gdd, res.GddS2, 1e-4, 0, "prism-pair GDD (negative)");
            Assert.Close(tod, res.TodS3, 1e-3, 0, "prism-pair TOD");
            Assert.True(res.GddS2 < 0, "anomalous GDD, as the textbook prism compressor");
            // the closed form at the carrier: beta' = 2 n' (Brewster, minimum deviation), so GDD = -4 L n'^2 lambda^3 / (2 pi c^2)
            double np = Deriv(u => FakeOpticStudio.SilicaIndex(u), 0.8, 0.01, 1) * 1e6; // per m
            Assert.Close(-lam * lam * lam * 4 * Lm * np * np / (2 * Math.PI * CLight * CLight), res.GddS2, 1e-4, 0, "GDD = -4 L n'^2 lambda^3 / (2 pi c^2)");
            Assert.True(res.FitRmsS < 1e-3 * res.DelaySpreadS, "the polynomial describes the group delay");
            var half = SampleStage("prisms", L / 2, PrismBand, "[ {'id': 'p', 'fromSurface': 2, 'toSurface': 6} ]", out var cfg2);
            Assert.Close(0.5, DispersionStages.Analyse(half, cfg2.Stages[0]).GddS2 / res.GddS2, 1e-4, 0, "GDD proportional to the separation");
        }

        [Test(Reference = "Martinez, IEEE JQE 23, 59 (1987): the stretcher is a grating pair of effective separation a + b - 2 f along the axis (negative: stretching); Treacy, IEEE JQE 5, 454 (1969)", Tolerance = "GDD 1e-5, TOD 1e-4, FOD 0.15")]
        public void Stage_MartinezStretcherEqualsTheTreacyPairOfNegativeSeparation()
        {
            const double ab = 700; // mm: a = b, f = 1000 mm, so a + b - 2 f = -600 mm
            var sample = SampleStage("martinez", ab, MartinezBand, "[ {'id': 'stretcher', 'fromSurface': 2, 'toSurface': 6, 'fitDegree': 5} ]", out var cfg);
            var res = DispersionStages.Analyse(sample, cfg.Stages[0]);
            double d = 1e-3 / FakeOpticStudio.MartinezLinesPerMm, gam = FakeOpticStudio.MartinezAoiDeg * Math.PI / 180;
            double th0 = Math.Asin(FakeOpticStudio.MartinezCarrierUm * 1e-6 / d - Math.Sin(gam));
            double G = (2 * ab - 2 * FakeOpticStudio.MartinezFocalLengthMm) * 1e-3 * Math.Cos(th0); // perpendicular separation of the equivalent pair
            // group delay of a Treacy pair as a function of omega (closed form), differentiated numerically about the carrier
            Func<double, double> tau = w =>
            {
                double lam = 2 * Math.PI * CLight / w, td = Math.Asin(lam / d - Math.Sin(gam));
                return G / CLight * (1 + Math.Cos(gam - td)) / Math.Cos(td);
            };
            double wc = 2 * Math.PI * CLight / 1.03e-6, hw = wc * 1e-3;
            double gdd = Deriv(tau, wc, hw, 1), tod = Deriv(tau, wc, hw, 2), fod = Deriv(tau, wc, hw * 3, 3);
            Assert.Close(GratingPairTerm.TreacyGdd(1.03e-6, 1 / d, gam, G, -1), gdd, 1e-6, 0, "the closed form of the group delay reproduces the Treacy GDD");
            Assert.Close(gdd, res.GddS2, 1e-5, 0, "Martinez GDD = Treacy(a + b - 2 f)");
            Assert.True(res.GddS2 > 0, "positive GDD: a stretcher");
            Assert.Close(tod, res.TodS3, 1e-4, 0, "Martinez TOD");
            Assert.Close(fod, res.FodS4, 0.15, 0, "Martinez FOD (the fourth-order term of a fit over a 3 % band)");
            // gratings at the focal planes (a = b = f): no dispersion at all
            var conj = SampleStage("martinez", FakeOpticStudio.MartinezFocalLengthMm, MartinezBand, "[ {'id': 's', 'fromSurface': 2, 'toSurface': 6} ]", out var cfg2);
            Assert.True(Math.Abs(DispersionStages.Analyse(conj, cfg2.Stages[0]).GddS2) < 1e-6 * Math.Abs(res.GddS2), "a = b = f: the gratings are conjugate, GDD 0");
        }

        [Test]
        public void Stage_ReplacesTheGapElementsWithOneTaylorElementThatRunsLikeTheTable()
        {
            var s = SampleStage("prisms", 500, PrismBand, "[ {'id': 'prisms', 'fromSurface': 2, 'toSurface': 6} ]", out var cfg);
            var notes = new System.Collections.Generic.List<string>();
            var withStage = SystemBuilder.Build(s, cfg, notes);
            var cfg0 = Cfg(("{ 'sampling': " + PrismBand + ", 'beam': {'waistRadiusM': 2e-3} }").Replace('\'', '"'));
            var table = SystemBuilder.Build(s, cfg0);
            Assert.True(table.Elements.Any(e => e.Type == "dispersion" && e.Json.Has("groupDelayS")), "without stages the gaps are tables");
            var el = withStage.Elements.Single(e => e.Id == "stage_prisms");
            Assert.True(el.Json.Has("gddS2") && el.Json.Has("todS3") && el.Json.Has("fodS4") && !el.Json.Has("groupDelayS"), "one Taylor element");
            Assert.True(withStage.Elements.Count(e => e.Type == "dispersion" && e.Json.Has("groupDelayS")) < table.Elements.Count(e => e.Type == "dispersion" && e.Json.Has("groupDelayS")), "the gap tables of the stage are gone");
            Assert.Equal(table.Elements.Count(e => e.Type == "interface"), withStage.Elements.Count(e => e.Type == "interface"), "interfaces are kept");
            Assert.True(notes.Any(x => x.StartsWith("stage 'prisms'") && x.Contains("GDD")), "a note with the numbers");
            Assert.Close(DispersionStages.Analyse(s, cfg.Stages[0]).GddS2, withStage.Source.GetArray("stages")[0].AsObject().GetDouble("gddS2", 0), 1e-12, 0, "source.stages");
            // the engine: the Taylor element and the table give the same dispersion at the carrier
            Func<SystemDescription, RunResult> run = sys => Go(sys, Spec(Gauss(0.8e-6, 20e-15, 1e-9), O("physics", O("absoluteIndex", false))));
            var rs = run(withStage); var rt = run(table);
            Assert.Close(rt.FinalSystem.GddS2, rs.FinalSystem.GddS2, 2e-3, 0, "GDD of the system: stage element == table");
            Assert.Close(rt.FinalSystem.TodS3, rs.FinalSystem.TodS3, 2e-2, 0, "TOD of the system: stage element == table");
            // analysed only
            var cfgOnly = Cfg(("{ 'sampling': " + PrismBand + ", 'beam': {'waistRadiusM': 2e-3}, 'stages': [ {'id': 'x', 'fromSurface': 2, 'toSurface': 6, 'replace': false} ] }").Replace('\'', '"'));
            var only = SystemBuilder.Build(s, cfgOnly);
            Assert.False(only.Elements.Any(e => e.Id == "stage_x"), "replace false keeps the tables");
            Assert.Equal(1, only.Source.GetArray("stages").Count, "but reports the stage");
        }

        [Test]
        public void Stage_ConfigErrorsNonlinearElementsAndSampleFileRoundTrip()
        {
            Assert.Throws<JsonException>(() => Cfg(@"{ ""stages"": [ {""fromSurface"": 3, ""toSurface"": 3} ] }"), "empty stage");
            Assert.Throws<JsonException>(() => Cfg(@"{ ""stages"": [ {""fromSurface"": 0, ""toSurface"": 3} ] }"), "from must be at least 1");
            Assert.Throws<JsonException>(() => Cfg(@"{ ""stages"": [ {""fromSurface"": 1, ""toSurface"": 3, ""fitDegree"": 2} ] }"), "degree below 3");
            var s = SampleStage("prisms", 500, PrismBand, "[ {'id': 'a', 'fromSurface': 2, 'toSurface': 40} ]", out var cfg);
            Assert.Throws<ArgumentException>(() => DispersionStages.Analyse(s, cfg.Stages[0]), "surface beyond the last");
            var few = SampleStage("prisms", 500, "{'minWavelengthM': 0.77e-6, 'maxWavelengthM': 0.83e-6, 'count': 4, 'carrierWavelengthM': 0.8e-6}", "[ {'id': 'a', 'fromSurface': 2, 'toSurface': 6} ]", out var cfgFew);
            Assert.Throws<ArgumentException>(() => DispersionStages.Analyse(few, cfgFew.Stages[0]), "too few wavelengths for the degree");
            // a nonlinear pass inside the stage is refused (the argon MPC has bulk elements)
            var os = new FakeOpticStudio("mpc");
            var cm = Cfg(@"{ ""sampling"": {""minWavelengthM"": 1.0e-6, ""maxWavelengthM"": 1.06e-6, ""count"": 12, ""carrierWavelengthM"": 1.03e-6}, ""beam"": {""waistRadiusM"": 0.2e-3},
                ""media"": [ { ""matchMaterial"": ""ARGON"", ""material"": ""Ar"", ""nonlinear"": true, ""definition"": { ""gas"": { ""species"": ""Ar"", ""pressureBar"": 1.5 } } } ],
                ""stages"": [ {""id"": ""cell"", ""fromSurface"": 1, ""toSurface"": 9} ] }");
            var sm = SampleFake(os, cm);
            Assert.Throws<JsonException>(() => SystemBuilder.Build(sm, cm), "nonlinear element inside a stage");
            // the sample file reproduces the stage (zemax-build without OpticStudio)
            var back = ZemaxSample.FromJson(JsonValue.Parse(s.ToJson().ToJson(false)).AsObject());
            var st = new StageExport { Id = "r", FromSurface = 2, ToSurface = 6 };
            Assert.Close(DispersionStages.Analyse(s, st).GddS2, DispersionStages.Analyse(back, st).GddS2, 1e-12, 0, "stage GDD from the saved sample");
        }

        // ---------------------------------------------------------------- crystal surfaces (Z5)

        private const string SlabBand = "{'minWavelengthM': 1.0e-6, 'maxWavelengthM': 1.06e-6, 'count': 12, 'carrierWavelengthM': 1.03e-6}";

        private static (ZemaxSample Sample, ExportConfig Cfg) SlabCrystal(string crystalsJson)
        {
            var cfg = Cfg(("{ 'sampling': " + SlabBand + ", 'beam': {'waistRadiusM': 0.3e-3}, 'crystals': " + crystalsJson + " }").Replace('\'', '"'));
            return (SampleFake(new FakeOpticStudio("slab"), cfg), cfg);
        }

        [Test(Reference = "direction cosines: cos(theta) = k.z_c, phi = atan2(k.y_c, k.x_c) in the crystal frame (rotation by beta about y; refracted ray at angle delta = th - asin(sin th / n) on the other side)", Tolerance = "1e-9 deg")]
        public void CrystalSurface_CutAnglesFromOrientationAndTheRefractedChiefRay()
        {
            var (s, cfg) = SlabCrystal("[ { 'matchMaterial': 'F_SILICA', 'crystal': 'BBO', 'interaction': { 'process': 'shg', 'type': 'I' }, 'orientation': { 'axis': [0, 0, 1] } } ]");
            Assert.True(s.Frames != null && s.Frames[2] != null && s.Frames[2].Length == 12, "the sampler keeps the local-to-global matrix of every surface");
            // the crystal frame of surface 2 is the global frame rotated by beta about y: z_c = (sin b, 0, cos b), x_c = (cos b, 0, -sin b)
            double beta = 25 * Math.PI / 180, th = 10 * Math.PI / 180, j = 5;
            s.Frames[2] = new[] { Math.Cos(beta), 0, Math.Sin(beta), 0, 1, 0, -Math.Sin(beta), 0, Math.Cos(beta), 0, 0, 0 };
            double lam = s.WavelengthsUm[s.NearestSample(s.CarrierUm)], n = FakeOpticStudio.SilicaIndex(lam), delta = th - Math.Asin(Math.Sin(th) / n);
            var notes = new System.Collections.Generic.List<string>();
            var sys = SystemBuilder.Build(s, cfg, notes);
            var c = sys.Elements.Single(e => e.Type == "crystal");
            var cut = c.Json.GetObject("cut");
            Assert.Close(beta + delta, cut.GetDouble("thetaDeg", 0) * Math.PI / 180, 1e-9, 0, "theta: angle between the refracted ray and the optic axis");
            Assert.Close(Math.PI, Math.Abs(cut.GetDouble("phiDeg", 0)) * Math.PI / 180, 1e-9, 0, "phi: the ray leans to -x_c");
            Assert.Equal("BBO", c.Json.GetString("crystal"), "crystal name");
            Assert.Close(5e-3 / Math.Cos(Math.Asin(Math.Sin(th) / FakeOpticStudio.SilicaIndex(lam))), c.Json.GetDouble("lengthM", 0), 1e-9, 0, "length: chief-ray path inside the plate");
            Assert.False(sys.Elements.Any(e => e.Type == "bulk"), "no bulk element for a crystal surface");
            Assert.Equal(2, sys.Elements.Count(e => e.Type == "interface"), "the faces stay interface elements");
            Assert.True(c.Json.GetObject("beam") != null, "sampled beam");
            Assert.True(notes.Any(x => x.Contains("theta =") && x.Contains("BBO")), "a note with the angles");
            // rotation about z: the crystal x axis turns, theta is the ray's tilt from the axis, phi follows
            double gam = 90 * Math.PI / 180;
            s.Frames[2] = new[] { Math.Cos(gam), -Math.Sin(gam), 0, Math.Sin(gam), Math.Cos(gam), 0, 0, 0, 1, 0, 0, 0 };
            var cut2 = SystemBuilder.Build(s, cfg).Elements.Single(e => e.Type == "crystal").Json.GetObject("cut");
            Assert.Close(delta, cut2.GetDouble("thetaDeg", 0) * Math.PI / 180, 1e-9, 0, "theta with the frame turned about z");
            Assert.Close(90, cut2.GetDouble("phiDeg", 0), 0, 1e-9, "phi = 90 deg when x_c = global y and the ray leans to -x");
            // the same orientation given through an optic axis in the local frame: axis along the ray inside gives theta = 0
            s.Frames[2] = new[] { 1.0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };
            var (s3, cfg3) = SlabCrystal("[ { 'matchMaterial': 'F_SILICA', 'crystal': 'LBO', 'interaction': { 'process': 'shg' }, 'orientation': { 'axis': [" + (-Math.Sin(delta)).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ", 0, " + Math.Cos(delta).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "], 'xAxis': [0, 1, 0] } } ]");
            var cut3 = SystemBuilder.Build(s3, cfg3).Elements.Single(e => e.Type == "crystal").Json.GetObject("cut");
            Assert.Close(0, cut3.GetDouble("thetaDeg", 1), 0, 1e-6, "ray along the axis: theta = 0");
        }

        [Test]
        public void CrystalSurface_RunsInTheEngineAndSampleFileKeepsTheFrames()
        {
            var (s, cfg) = SlabCrystal("[ { 'matchMaterial': 'F_SILICA', 'interaction': { 'process': 'shg', 'type': 'I' }, 'cut': { 'thetaDeg': 23.4, 'phiDeg': 0 }, 'temperatureC': 25 } ]".Replace("'F_SILICA', ", "'F_SILICA', 'crystal': 'BBO', "));
            var sys = SystemBuilder.Build(s, cfg);
            var c = sys.Elements.Single(e => e.Type == "crystal");
            Assert.Close(23.4, c.Json.GetObject("cut").GetDouble("thetaDeg", 0), 0, 1e-12, "an explicit cut passes through");
            Assert.Close(25, c.Json.GetDouble("temperatureC", 0), 0, 1e-12, "other keys go to the element");
            var r = Go(sys, Spec(Gauss(1.03e-6, 200e-15, 1e-6)));
            Assert.True(r.Compiled.Elements.Any(e => e.Active is Crystals.CrystalElement), "the engine compiles the exported crystal element");
            Assert.True(r.Output.TotalEnergyJ() > 0, "and propagates through it");
            var back = ZemaxSample.FromJson(JsonValue.Parse(s.ToJson().ToJson(false)).AsObject());
            Assert.Equal(s.Frames.Length, back.Frames.Length, "frames survive the sample file");
            Assert.Close(s.Frames[3][0], back.Frames[3][0], 0, 0, "frame entries");
            // replay of a recorded session gives the same frames
            var rec = new RecordingOpticStudio(new FakeOpticStudio("slab"));
            var s1 = SampleFake(rec, cfg);
            string path = Path.Combine(Path.GetTempPath(), "uf_session_" + Guid.NewGuid().ToString("N") + ".json");
            rec.Save(path);
            var s2 = SampleFake(new ReplayOpticStudio(path), cfg);
            File.Delete(path);
            Assert.Close(s1.Frames[2][4], s2.Frames[2][4], 0, 0, "frames from the replayed session");
        }

        [Test]
        public void CrystalSurface_MaterialNamesAndConfigErrors()
        {
            Assert.Equal("BBO", CrystalNames.FromZemax("BBO"), "name");
            Assert.Equal("BBO", CrystalNames.FromZemax("bbo_o"), "ordinary tag");
            Assert.Equal("BBO", CrystalNames.FromZemax("BBO-E"), "extraordinary tag");
            Assert.Equal("LBO", CrystalNames.FromZemax("LBO (X)"), "axis tag");
            Assert.Equal("MgO:LiNbO3", CrystalNames.FromZemax("MGO:LINBO3"), "punctuation and case");
            Assert.True(CrystalNames.FromZemax("N-BK7") == null && CrystalNames.FromZemax("") == null, "glass and empty are not crystals");
            // automatic mapping from the Zemax material name
            var os = new FakeOpticStudio("slab"); os.Rows[2].Material = "BBO_O";
            var cfg = Cfg(("{ 'sampling': " + SlabBand + ", 'crystals': [ { 'matchMaterial': 'BBO_O', 'interaction': { 'process': 'shg' } } ] }").Replace('\'', '"'));
            var el = SystemBuilder.Build(SampleFake(os, cfg), cfg).Elements.Single(e => e.Type == "crystal");
            Assert.Equal("BBO", el.Json.GetString("crystal"), "BBO_O mapped to BBO");
            Assert.Throws<JsonException>(() => SystemBuilder.Build(SampleFake(new FakeOpticStudio("slab"), cfg), Cfg(("{ 'sampling': " + SlabBand + ", 'crystals': [ { 'matchMaterial': 'F_SILICA', 'interaction': { 'process': 'shg' } } ] }").Replace('\'', '"'))), "fused silica is not a crystal and no name was given");
            Assert.Throws<JsonException>(() => Cfg("{ 'crystals': [ { 'matchMaterial': 'X' } ] }".Replace('\'', '"')), "interaction required");
            Assert.Throws<JsonException>(() => Cfg("{ 'crystals': [ { 'interaction': {'process': 'shg'} } ] }".Replace('\'', '"')), "needs a match");
            Assert.Throws<JsonException>(() => Cfg("{ 'crystals': [ { 'matchMaterial': 'X', 'interaction': {'process': 'shg'}, 'cut': 'auto', 'orientation': {} } ] }".Replace('\'', '"')), "cut or orientation");
            Assert.Throws<JsonException>(() => Cfg("{ 'crystals': [ { 'matchMaterial': 'X', 'interaction': {'process': 'shg'}, 'orientation': { 'axis': [0,0,1], 'xAxis': [0,0,2] } } ] }".Replace('\'', '"')), "x axis along the optic axis");
            Assert.Throws<JsonException>(() => Cfg("{ 'crystals': [ { 'matchMaterial': 'X', 'interaction': {'process': 'shg'}, 'orientation': { 'axis': [0,0,0] } } ] }".Replace('\'', '"')), "zero axis");
        }
    }
}
