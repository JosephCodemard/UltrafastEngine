using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Crystals;
using UltrafastEngine.Engine;
using UltrafastEngine.Lasers;
using UltrafastEngine.Models;
using UltrafastEngine.Results;
using UltrafastEngine.Schema;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Fixes from the reference audit (work package C4 of the reference audit, history stage 45): declared defaults and keys
    /// agree with the code, declaration links point at existing pages, the biaxial crystal class is inferred, the crystal detune moves
    /// phi in the XY plane, the memory estimate counts a nonlinear spatial element, and the CLI energy line does not print a gain as a percentage.</summary>
    [TestArea("Reference audit fixes (C4)")]
    public class ReferenceAuditTests
    {
        private static string Def(string category, string comp, string key) => OptionRegistry.Get(category, comp).Params.First(p => p.Name == key).Default;

        [Test(Reference = "the registry states what the code does", Tolerance = "exact")]
        public void RegistryDefaults_AgreeWithTheCode()
        {
            Assert.Equal(Migrations.SystemVersion.ToString(), Def("system", "", "version"), "system.version default is the written version");
            Assert.Equal("sequential", Def("system", "", "topology"), "topology is declared");
            Assert.Equal("auto", Def("element", "bulk", "dispersionSource"), "dispersionSource default");
            Assert.True(OptionRegistry.Get("element", "bulk").Params.First(p => p.Name == "dispersionSource").Enum.Contains("auto"), "auto is an allowed value");
            Assert.Equal("false", Def("element", "crystal", "seedNoise"), "seedNoise declared default");
            Assert.Equal("4", Def("pump", "", "order"), "pump order default");
            Assert.True(OptionRegistry.Get("element", "gain").Params.Concat(OptionRegistry.Common("gainCommon").SelectMany(c => c.Params)).Any(p => p.Name == "n2") || OptionRegistry.Get("group", "gainCommon").Params.Any(p => p.Name == "n2"), "gain n2 is declared");
            // a crystal without "seedNoise" does not seed noise
            var cr = Compiler.Compile(Sys(O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-3, "interaction", O("process", "shg", "type", "I"), "overlap", O("model", "planeWave", "radiusM", 100e-6))), Spec(Gauss(1030e-9, 1e-12, 1e-9)));
            Assert.False(((CrystalElement)cr.Elements[0].Active).SeedNoise, "seedNoise is off unless asked for");
        }

        [Test(Reference = "every Doc link of the registry names an existing page", Tolerance = "exact")]
        public void DeclarationLinks_PointAtExistingPages()
        {
            string docs = Path.Combine(SchemaTests.RepoRoot(), "docs");
            foreach (var spec in OptionRegistry.All.Where(s => s.Origin == "core"))
            {
                if (string.IsNullOrEmpty(spec.Doc)) continue;
                string page = spec.Doc.Split('#')[0];
                Assert.True(File.Exists(Path.Combine(docs, page)), spec.Category + " " + spec.Name + " links " + spec.Doc + ", which does not exist");
            }
            foreach (var spec in OptionRegistry.All.Where(s => s.Origin == "core"))
            {
                string text = spec.Summary + " " + string.Join(" ", spec.Params.Select(p => p.Description));
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"docs/reference/([a-z0-9-]+\.md)"))
                    Assert.True(File.Exists(Path.Combine(docs, "reference", m.Groups[1].Value)), spec.Name + " mentions docs/reference/" + m.Groups[1].Value + ", which does not exist");
            }
        }

        [Test(Reference = "a system file written by the engine reads back with its substrates and topology", Tolerance = "exact")]
        public void SystemFile_SubstratesAndTopology_AreKnownKeys()
        {
            var o = O("format", "ultrafast-system", "version", 3, "name", "t", "topology", "sequential", "substrates", O("s1", O("material", "FusedSilica", "thicknessM", 1e-3)),
                "elements", A(O("id", "g", "type", "gap", "lengthM", 0.01, "material", "Vacuum")));
            var s = SystemDescription.FromJson(o);
            Assert.False(s.Extra.Has("substrates"), "substrates is not copied into Extra");
            Assert.False(s.Extra.Has("topology"), "topology is not copied into Extra");
        }

        [Test(Reference = "a user crystal with ny is biaxial; the class key overrides; disagreement is noted", Tolerance = "exact")]
        public void UserCrystal_ClassIsInferredFromTheIndexKeys()
        {
            var reg = ModelRegistry.CreateDefault();
            JsonObject Idx(double n) => O("kind", "constant", "value", n);
            var tri = CrystalLibrary.FromJson(O("name", "tri", "nx", Idx(1.5), "ny", Idx(1.6), "nz", Idx(1.7)), reg, 20, "test");
            Assert.Equal("biaxial", tri.OpticalClass, "nx, ny, nz");
            var two = CrystalLibrary.FromJson(O("name", "two", "nx", Idx(1.5), "nz", Idx(1.7)), reg, 20, "test");
            Assert.Equal("biaxial", two.OpticalClass, "nx and nz without no / ne");
            var uni = CrystalLibrary.FromJson(O("name", "uni", "no", Idx(1.5), "ne", Idx(1.7)), reg, 20, "test");
            Assert.Equal("uniaxial", uni.OpticalClass, "no, ne");
            Assert.Equal(0, uni.Notes.Count, "no note for a consistent crystal");
            var forced = CrystalLibrary.FromJson(O("name", "f", "class", "uniaxial", "nx", Idx(1.5), "ny", Idx(1.6), "nz", Idx(1.7)), reg, 20, "test");
            Assert.Equal("uniaxial", forced.OpticalClass, "an explicit class wins");
            Assert.True(forced.Notes.Any(x => x.Contains("ny")), "and the disagreement is noted: " + string.Join(" | ", forced.Notes));
            var bi = CrystalLibrary.FromJson(O("name", "b", "class", "biaxial", "no", Idx(1.5), "ne", Idx(1.7)), reg, 20, "test");
            Assert.True(bi.Notes.Any(x => x.Contains("biaxial")), "biaxial class with no / ne is noted");
        }

        [Test(Category = "physics", Reference = "sinc²(Δk L / 2): the detune moves phi in the XY plane (LBO type I SHG), as phaseMatchingCurve does", Tolerance = "1 %")]
        public void Crystal_DetuneInTheXyPlane_MovesPhi()
        {
            double eta0 = double.NaN; bool anyMismatch = false;
            foreach (double det in new[] { 0.0, 0.15, 0.3 })
            {
                var sys = Sys(O("id", "lbo", "type", "crystal", "crystal", "LBO", "lengthM", 5e-3, "interaction", O("process", "shg", "type", "I"),
                    "detuneDeg", det, "overlap", O("model", "planeWave", "radiusM", 100e-6), "chi3", false, "output", "sh"));
                var cr = Compiler.Compile(sys, Spec(Gauss(1064e-9, 3e-12, 1e-9)));
                var ce = (CrystalElement)cr.Elements[0].Active;
                Assert.Equal("XY", ce.Plane, "LBO type I SHG is phase matched in XY");
                var r = Go(sys, Spec(Gauss(1064e-9, 3e-12, 1e-9), O("physics", O("selfSteepening", false))));
                var v = r.Records[0].Values;
                if (det == 0) { eta0 = v["conversionEfficiency"]; Assert.Less(Math.Abs(v["deltaK0PerM"]) * 5e-3, 1e-2, "phase matched at the auto cut"); continue; }
                double a = v["deltaK0PerM"] * 5e-3 / 2;
                Assert.Greater(Math.Abs(a), 0.2, "the detune changes the mismatch (it would not if it moved theta, which is 90 deg in XY)");
                Assert.Close(Math.Pow(Math.Sin(a) / a, 2), v["conversionEfficiency"] / eta0, 0.01, 0, "sinc^2 at " + det + " deg");
                anyMismatch = true;
            }
            Assert.True(anyMismatch, "detuned points ran");
        }

        [Test(Reference = "hand count: 10 arrays of M x N complex samples per nonlinear spatial element", Tolerance = "exact")]
        public void MemoryEstimate_CountsTheStateOfANonlinearSpatialElement()
        {
            var tv = O("model", "radial", "points", 24, "spectralSamples", 8, "initialProfile", O("kind", "gaussian", "radiusM", 1e-3));
            JsonObject Bulk(bool nl) => O("id", "b", "type", "bulk", "lengthM", 0.01, "material", "FusedSilica", "nonlinear", nl, "transverse", tv);
            var run = Spec(Gauss(1030e-9, 100e-15, 1e-6), O("grid", O("auto", false, "n", 4096, "windowS", 20e-12)));
            var lin = Compiler.Compile(Sys(Bulk(false)), run).Memory;
            var nl = Compiler.Compile(Sys(Bulk(true)), run).Memory;
            Assert.Equal(Math.Max(24L * 4096 * 16, 8L * 24 * 8 * 16), lin.WorkspaceBytes, "a linear spatial element: unchanged");
            Assert.Equal(10L * 24 * 4096 * 16, nl.WorkspaceBytes, "nonlinear: 10 arrays of M x N");
            Assert.Greater(nl.TotalBytes, 5 * lin.TotalBytes - 4 * lin.PulseBytes, "the estimate is several times the linear one");
        }

        [Test(Reference = "auto polarisation that becomes vector counts the profile twice", Tolerance = "exact")]
        public void MemoryEstimate_AutoThatBecomesVector_CountsTwoPolarisations()
        {
            var tv = O("model", "radial", "points", 20, "spectralSamples", 6, "initialProfile", O("kind", "gaussian", "radiusM", 1e-3));
            var gap = O("id", "g", "type", "gap", "lengthM", 0.01, "material", "Vacuum", "transverse", tv);
            var grid = O("grid", O("auto", false, "n", 4096, "windowS", 20e-12));
            var px = Compiler.Compile(Sys(gap), Spec(Gauss(1030e-9, 100e-15, 1e-6), grid)).Memory;
            Assert.Equal(2L * 20 * 6 * 16, px.ProfileBytes, "x polarised: scalar (the element + the pulse in flight)");
            var pulse = Gauss(1030e-9, 100e-15, 1e-6); pulse.Set("polarization", "45");
            var p45 = Compiler.Compile(Sys(gap), Spec(pulse, grid)).Memory;
            Assert.Equal(2 * px.ProfileBytes, p45.ProfileBytes, "45 degrees: auto is vector, twice the profile");
        }

        [Test(Reference = "oscillator element keys declared in the schema are read", Tolerance = "exact")]
        public void Oscillator_ElementLevelConvergenceKeys_AreRead()
        {
            var osc = O("id", "laser", "type", "oscillator", "model", "haus", "repRateHz", 80e6, "outputCoupler", 0.05,
                "gain", O("smallSignalGain", 1.5, "saturationEnergyJ", 5e-9, "bandwidthM", 100e-9), "lossPerRoundTrip", 0.02, "gddFs2", -500.0,
                "start", "pulse", "tolerance", 3e-7, "checkEvery", 7, "snapshots", 33);
            var cr = Compiler.Compile(Sys(osc), Spec(Gauss(800e-9, 60e-15, 1e-9), O("grid", O("auto", false, "n", 4096, "windowS", 8e-12))));
            var s = ((OscillatorElement)cr.Elements[0].Active).S;
            Assert.Close(3e-7, s.Tolerance, 0, 0, "tolerance"); Assert.Equal(7, s.CheckEvery, "checkEvery"); Assert.Equal(33, s.RecordSnapshots, "snapshots");
            osc.Set("roundTrips", O("max", 100, "tolerance", 1e-4));
            s = ((OscillatorElement)Compiler.Compile(Sys(osc), Spec(Gauss(800e-9, 60e-15, 1e-9), O("grid", O("auto", false, "n", 4096, "windowS", 8e-12)))).Elements[0].Active).S;
            Assert.Close(1e-4, s.Tolerance, 0, 0, "the roundTrips object wins"); Assert.Equal(100, s.MaxRoundTrips, "max");
        }

        [Test(Reference = "the CLI energy line: a loss as a percentage, a gain as a factor", Tolerance = "exact")]
        public void TransmissionText_GainIsNotAPercentage()
        {
            Assert.Equal("T = 93.20 %", RunResult.TransmissionText(0.932), "a loss");
            Assert.Equal("gain x1.985E+08", RunResult.TransmissionText(198479399.89).Replace("e+", "E+"), "a seed amplified 2e8 times");
            Assert.Equal("T = 141.59 %", RunResult.TransmissionText(1.4159), "a modest gain stays a percentage");
            Assert.Equal("T unknown", RunResult.TransmissionText(double.NaN), "not a number");
        }
    }
}
