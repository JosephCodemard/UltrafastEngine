using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Api;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Plugins.Hitran;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The free-induction-decay (FID) diagnostics of the hitran plugin (command "hitran.fid", WP MB6): a single Lorentzian line gives the
    /// analytic FID amplitude and decay; the amplitude does not depend on the width; bands split the energy; the pressure scan follows the width;
    /// the command agrees with a full run through the delayed-light ledger.</summary>
    [TestArea("HITRAN FID diagnostics")]
    public class HitranFidTests
    {
        private const double Lam = 1030e-9;
        private const double Tau = 20e-15;
        private const double Pe = 1e-6;     // pulse energy (J)

        private static HitranLine Line(double nu, double s, double gamma) => new HitranLine { Molecule = 1, Isotopologue = 1, NuCm1 = nu, S = s, A = 0, GammaAir = gamma, GammaSelf = gamma, ElowerCm1 = 100, NAir = 0.7, DeltaAir = 0 };

        private static string WriteLines(params HitranLine[] lines)
        {
            // CSV (the HAPI columns): the 160-character .par format cannot hold a width above 1 cm-1 (F5.4)
            string path = Path.Combine(Path.GetTempPath(), "uf_fid_" + Guid.NewGuid().ToString("N") + ".csv");
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            File.WriteAllLines(path, new[] { "molec_id,local_iso_id,nu,sw,a,gamma_air,gamma_self,elower,n_air,delta_air" }.Concat(lines.Select(l =>
                string.Join(",", l.Molecule.ToString(ic), l.Isotopologue.ToString(ic), l.NuCm1.ToString("R", ic), l.S.ToString("R", ic), l.A.ToString("R", ic), l.GammaAir.ToString("R", ic),
                    l.GammaSelf.ToString("R", ic), l.ElowerCm1.ToString("R", ic), l.NAir.ToString("R", ic), l.DeltaAir.ToString("R", ic)))));
            return path;
        }

        private static JsonObject Air(string file, double pressurePa = 101325.0, double cutoff = 1000.0)
            => O("kind", "hitran", "humidity", 0.5, "pressurePa", pressurePa, "species", O("H2O", file), "rangeCm1", new[] { 9000.0, 10500.0 }, "cutoffCm1", cutoff);

        private static HitranAirIndex Index(JsonObject air) => HitranAirIndex.FromSpec(new ModelSpec("hitran", air, ModelSource.EngineDefault, "test"));

        private static JsonObject Request(JsonObject air, double lengthM, double windowS, params object[] extra)
        {
            var r = O("command", FidDiagnostics.CommandName, "air", air, "lengthM", lengthM, "windowS", windowS, "pulse", O("centerWavelengthM", Lam, "durationFwhmS", Tau, "energyJ", Pe));
            for (int i = 0; i + 1 < extra.Length; i += 2)
            {
                string key = (string)extra[i]; object v = extra[i + 1];
                if (v is double[][] m) r.Set(key, JsonValue.FromMatrix(m));
                else r.Set(key, O("v", v)["v"]);
            }
            return r;
        }

        /// <summary>Optically thin path length (m): alpha0 L = 1e-3 for line j, alpha0 = 100 S / (pi gamma) per metre.</summary>
        private static double ThinLength(HitranAirIndex idx, int j) { var l = idx.Lines.LineAt(j); return 1e-3 / (100.0 * l.StrengthCm2 / (Math.PI * l.GammaLCm1)); }

        /// <summary>Analytic energy (J) behind the pulse in [t0, t1] of one thin Lorentzian line at the carrier offset dOmega: (a0 Gamma/2 L)^2 |A(w)|^2 (e^{-2 G t0} - e^{-2 G t1}) / (2 G)
        /// for a Gaussian pulse: |A(w)|^2 = P0 tau^2 pi / (2 ln 2) exp(-(dw tau)^2 / (4 ln 2)).</summary>
        private static double AnalyticEnergy(HitranAirIndex idx, int j, double lengthM, double dOmega, double t0, double t1)
        {
            var l = idx.Lines.LineAt(j);
            double ln2 = Math.Log(2.0), c = 299792458.0;
            double gamma = 2 * Math.PI * c * 100.0 * l.GammaLCm1;
            double a0 = 100.0 * l.StrengthCm2 / (Math.PI * l.GammaLCm1);                    // 1/m
            double p0 = Pe / (Tau * Math.Sqrt(Math.PI / (4 * ln2)));
            double a2 = p0 * Tau * Tau * Math.PI / (2 * ln2) * Math.Exp(-dOmega * dOmega * Tau * Tau / (4 * ln2));
            double amp = a0 * lengthM * gamma / 2.0;
            return amp * amp * a2 * (Math.Exp(-2 * gamma * t0) - Math.Exp(-2 * gamma * t1)) / (2 * gamma);
        }

        private static double Nu0 => 1e7 / (Lam * 1e9);

        [Test(Reference = "one thin Lorentzian line: |fid(t)| = (alpha0 L Gamma / 2) |A(w0)| exp(-Gamma t), Gamma = 2 pi c gamma_L; power e-fold 1/(2 Gamma), field e-fold 1/Gamma",
              Tolerance = "3 % of the window energy (cutoff ripple, thin-limit correction alpha0 L / 4); 2 % of the e-fold time")]
        public void SingleLorentzianLine_GivesTheAnalyticFidAmplitudeAndDecay()
        {
            string file = WriteLines(Line(Nu0, 1e-21, 1.5));
            try
            {
                var air = Air(file); var idx = Index(air); double L = ThinLength(idx, 0);
                var l = idx.Lines.LineAt(0); double gamma = 2 * Math.PI * 299792458.0 * 100.0 * l.GammaLCm1, t2 = 1.0 / gamma;
                Assert.True(l.GammaDCm1 < 0.02 * l.GammaLCm1, "the line is Lorentzian (Doppler width 1 % of the Lorentz width)");
                var res = Commands.Execute(Request(air, L, 220e-12, "windowsS", new[] { new[] { 0.5 * t2, 1.5 * t2 }, new[] { 1.5 * t2, 3.0 * t2 }, new[] { -20.0 * t2, -200e-15 } }, "fitWindowS", new[] { 0.5 * t2, 3.0 * t2 }, "byMolecule", false));
                var w = res.GetArray("windows");
                double e1 = w[0].AsObject().GetDouble("energyJ", 0), e2 = w[1].AsObject().GetDouble("energyJ", 0);
                Assert.Close(AnalyticEnergy(idx, 0, L, 0, 0.5 * t2, 1.5 * t2), e1, 0.03, 0, "FID energy in the first window");
                Assert.Close(AnalyticEnergy(idx, 0, L, 0, 1.5 * t2, 3.0 * t2), e2, 0.03, 0, "FID energy in the second window");
                Assert.True(w[2].AsObject().GetDouble("energyJ", 0) < 1e-4 * e1, "causality: no FID before the pulse");
                double ln2 = Math.Log(2.0), p0 = Pe / (Tau * Math.Sqrt(Math.PI / (4 * ln2))), a2 = p0 * Tau * Tau * Math.PI / (2 * ln2);
                double a0L = 100.0 * l.StrengthCm2 / (Math.PI * l.GammaLCm1) * L;
                Assert.Close(a0L * gamma * a2 / (2 * Pe), res.GetDouble("absorbedFraction", 0), 0.03, 0, "absorbed fraction (spectral overlap) = alpha0 L Gamma |A(w0)|^2 / (2 E)");
                var dec = res.GetObject("decay");
                Assert.Close(0.5 * t2, dec.GetDouble("intensityEfoldS", 0), 0.02, 0, "power e-fold = 1/(2 Gamma)");
                Assert.Close(t2, dec.GetDouble("fieldEfoldS", 0), 0.02, 0, "field e-fold = 1/Gamma");
                // the line list: initial field relative to the pulse peak, from the same line strength (independent of the window energies)
                var top = res.GetArray("lines")[0].AsObject();
                double amp0 = top.GetDouble("initialFieldRelPeak", 0), peakAmp = Math.Sqrt(Pe / (Tau * Math.Sqrt(Math.PI / (4 * Math.Log(2.0)))));
                double fromEnergy = Math.Sqrt(e1 * 2 * gamma / (Math.Exp(-2 * gamma * 0.5 * t2) - Math.Exp(-2 * gamma * 1.5 * t2))) / peakAmp;
                Assert.Close(amp0, fromEnergy, 0.02, 0, "initial FID field / pulse peak field: line list against the simulated trace");
                Assert.Close(t2, top.GetDouble("lorentzFieldEfoldS", 0), 1e-12, 0, "reported Lorentz e-fold = 1/Gamma");
            }
            finally { File.Delete(file); }
        }

        [Test(Reference = "the initial FID amplitude (alpha0 Gamma / 2 = 1e4 c S) does not depend on the line width at equal S L; the decay rate follows the width", Tolerance = "3 % of the extrapolated initial amplitude, 2 % of the e-fold time")]
        public void FidAmplitude_DoesNotDependOnTheWidth_TheDecayDoes()
        {
            double L = double.NaN; var amps = new double[2]; var listed = new double[2]; int k = 0;
            foreach (double g in new[] { 1.0, 2.0 })
            {
                string file = WriteLines(Line(Nu0, 1e-21, g));
                try
                {
                    var air = Air(file); var idx = Index(air);
                    if (double.IsNaN(L)) L = ThinLength(idx, 0);              // the same path for both widths: equal S L
                    double gamma = 2 * Math.PI * 299792458.0 * 100.0 * idx.Lines.LineAt(0).GammaLCm1, t2 = 1.0 / gamma;
                    var res = FidDiagnostics.Run(Request(air, L, 220e-12, "windowsS", new[] { new[] { 0.0, 1.0 * t2 } }, "fitWindowS", new[] { 0.3 * t2, 2.5 * t2 }, "byMolecule", false));
                    double e = res.GetArray("windows")[0].AsObject().GetDouble("energyJ", 0);
                    amps[k] = Math.Sqrt(e * 2 * gamma / (1 - Math.Exp(-2 * gamma * t2)));                 // field at t = 0 from the window energy and the decay
                    listed[k] = res.GetArray("lines")[0].AsObject().GetDouble("initialFieldRelPeak", 0);
                    Assert.Close(AnalyticEnergy(idx, 0, L, 0, 0.0, 1.0 * t2), e, 0.03, 0, "energy behind the pulse, gamma = " + g);
                    Assert.Close(0.5 * t2, res.GetObject("decay").GetDouble("intensityEfoldS", 0), 0.02, 0, "decay time, gamma = " + g);
                    k++;
                }
                finally { File.Delete(file); }
            }
            Assert.Close(amps[0], amps[1], 0.03, 0, "initial FID amplitude is the same at 1 and 2 cm-1");
            Assert.Close(listed[0], listed[1], 1e-9, 0, "the line list's initial amplitude does not depend on the width");
        }

        [Test(Reference = "two thin Lorentzian lines in two bands: each band gives its own analytic energy; the shares add to 1", Tolerance = "3 % of each band's energy; 2 % for the shares' sum")]
        public void Bands_SplitTheEnergyAndTheSharesCloseToOne()
        {
            double nu2 = Nu0 + 60.0;
            string file = WriteLines(Line(Nu0, 1e-21, 1.5), Line(nu2, 3e-21, 3.0));
            try
            {
                var air = Air(file); var idx = Index(air);
                double L = 1e-3 / (100.0 * idx.Lines.LineAt(0).StrengthCm2 / (Math.PI * idx.Lines.LineAt(0).GammaLCm1));
                double t2a = 1.0 / (2 * Math.PI * 299792458.0 * 100.0 * idx.Lines.LineAt(0).GammaLCm1);
                double d2 = 2 * Math.PI * 299792458.0 * 100.0 * 60.0;
                double t0 = 0.5 * t2a, t1 = 2.0 * t2a;
                var res = FidDiagnostics.Run(Request(air, L, 220e-12, "windowsS", new[] { new[] { t0, t1 } }, "fitWindowS", new[] { t0, t1 }, "byMolecule", false,
                    "bands", new JsonArray(new JsonValue[] { O("name", "a", "rangeCm1", new[] { Nu0 - 20, Nu0 + 20 }), O("name", "b", "rangeCm1", new[] { nu2 - 20, nu2 + 20 }) })));
                var comps = res.GetArray("components");
                Assert.Close(1, comps[0].AsObject().GetInt("lines", 0), 0, 0, "band a holds one line");
                double ea = comps[0].AsObject().GetArray("windows")[0].AsObject().GetDouble("energyJ", 0), eb = comps[1].AsObject().GetArray("windows")[0].AsObject().GetDouble("energyJ", 0);
                Assert.Close(AnalyticEnergy(idx, 0, L, 0, t0, t1), ea, 0.03, 0, "band a");
                Assert.Close(AnalyticEnergy(idx, 1, L, d2, t0, t1), eb, 0.03, 0, "band b (pulse spectrum weight at 60 cm-1 included)");
                double share = comps[0].AsObject().GetArray("windows")[0].AsObject().GetDouble("share", 0) + comps[1].AsObject().GetArray("windows")[0].AsObject().GetDouble("share", 0);
                Assert.Close(1.0, share, 0.02, 0, "shares of a partition add to 1 in the thin limit");
            }
            finally { File.Delete(file); }
        }

        [Test(Reference = "gamma_self = gamma_air: the Lorentz width is proportional to the pressure, so the FID decay time scales as 1/p (with gamma_self != gamma_air the water partial pressure at fixed humidity breaks exact proportionality)", Tolerance = "3 % of the decay-time ratio")]
        public void PressureScan_DecayFollowsTheBroadening()
        {
            string file = WriteLines(Line(Nu0, 1e-21, 1.5));
            try
            {
                var air = Air(file); var idx = Index(air); double L = ThinLength(idx, 0);
                double t2 = 1.0 / (2 * Math.PI * 299792458.0 * 100.0 * idx.Lines.LineAt(0).GammaLCm1);
                var res = FidDiagnostics.Run(Request(air, L, 220e-12, "windowsS", new[] { new[] { 0.0, t2 } }, "fitWindowS", new[] { 0.5 * t2, 2.5 * t2 }, "byMolecule", false, "pressuresPa", new[] { 101325.0, 151987.5 }));
                var rows = res.GetArray("pressureScan");
                double r1 = rows[0].AsObject().GetDouble("intensityEfoldS", 0), r2 = rows[1].AsObject().GetDouble("intensityEfoldS", 0);
                Assert.Close(1.5, r1 / r2, 0.03, 0, "decay time falls as 1/p");
                Assert.Close(0.5 * t2, r1, 0.03, 0, "1 atm decay time");
                Assert.Close(rows[0].AsObject().GetDouble("strongestLineLorentzFieldEfoldS", 0) / rows[1].AsObject().GetDouble("strongestLineLorentzFieldEfoldS", 0), r1 / r2, 0.03, 0, "reported Lorentz e-fold ratio");
            }
            finally { File.Delete(file); }
        }

        [Test(Reference = "one thin Lorentzian line with self-broadening: gamma_L = (296/T)^n_air [gamma_air (1 - x) + gamma_self x]; window energy (x S)^2 (e^{-2 G t0} - e^{-2 G t1}) / (2 G) up to the shared factor, G = 2 pi c gamma_L", Tolerance = "1e-12 width; 3 % of each window energy; 1 % of the humidity ratio")]
        public void HumidityScan_SelfBroadening_PullsTheWindowEnergyBelowTheSquareLaw()
        {
            // The FID amplitude goes with the water column (x S), so the energy at a fixed delay would follow x^2, but self-broadening (gamma_self
            // about 5 gamma_air for water) widens the line as x grows and the ring decays faster: in a window at t the ratio between two humidities
            // is (x2/x1)^2 times exp(-2 (G2 - G1) t) (times the ratio of the window integrals). Tutorial 10 sees this as humidity ratios 3-5 %
            // below the square law in 40-100 ps (11 % / 6 % in 100-400 ps); with gamma_self set to gamma_air the square law holds to 1e-4.
            const double gAir = 0.4, gSelf = 2.0;
            string file = WriteLines(new HitranLine { Molecule = 1, Isotopologue = 1, NuCm1 = Nu0, S = 1e-21, A = 0, GammaAir = gAir, GammaSelf = gSelf, ElowerCm1 = 100, NAir = 0.7, DeltaAir = 0 });
            try
            {
                double Air20(double rh, out HitranAirIndex idx, out double x)
                {
                    var air = Air(file).Set("humidity", rh); idx = Index(air);
                    x = new CiddorAirIndex(20, 101325, rh, 450).WaterVaporMoleFraction;
                    double expectedWidth = Math.Pow(296.0 / 293.15, 0.7) * (gAir * (1 - x) + gSelf * x);
                    Assert.Close(expectedWidth, idx.Lines.LineAt(0).GammaLCm1, 1e-12, 0, "Lorentz width at RH " + rh);
                    return 2 * Math.PI * 299792458.0 * 100.0 * idx.Lines.LineAt(0).GammaLCm1;
                }
                double g6 = Air20(0.9, out var idx6, out double x6), g2 = Air20(0.1, out var idx2, out double x2);
                double L = ThinLength(idx6, 0);                     // thin for the wetter air, so thin for both
                double t0 = 1.0 / g6, t1 = 3.0 / g6;
                var e = new double[2]; int k = 0;
                foreach (var (rh, idx) in new[] { (0.9, idx6), (0.1, idx2) })
                {
                    var res = FidDiagnostics.Run(Request(Air(file).Set("humidity", rh), L, 220e-12, "windowsS", new[] { new[] { t0, t1 } }, "byMolecule", false));
                    e[k] = res.GetArray("windows")[0].AsObject().GetDouble("energyJ", 0);
                    Assert.Close(AnalyticEnergy(idx, 0, L, 0, t0, t1), e[k], 0.03, 0, "window energy at RH " + rh);
                    k++;
                }
                double analytic = AnalyticEnergy(idx6, 0, L, 0, t0, t1) / AnalyticEnergy(idx2, 0, L, 0, t0, t1);
                double square = (x6 / x2) * (x6 / x2);
                Assert.Close(analytic, e[0] / e[1], 0.01, 0, "humidity ratio of the window energy");
                Assert.Less(analytic / square, 0.9, "the self-broadened ratio lies well below the square law (x_w = " + x2.ToString("G3") + " -> " + x6.ToString("G3") + ")");
            }
            finally { File.Delete(file); }
        }

        [Test(Reference = "the command (linear response on its own grid) against a full run through the delayed-light ledger (grid.tail)", Tolerance = "6 % of the energy behind the pulse")]
        public void Command_AgreesWithAFullRunThroughTheTailLedger()
        {
            double nu0 = Nu0;
            string file = WriteLines(Line(nu0, 3e-22, 0.1), Line(nu0 + 1.7, 1e-22, 0.1), Line(nu0 - 2.3, 2e-22, 0.1));
            try
            {
                var air = O("kind", "hitran", "humidity", 0.4, "species", O("H2O", file), "rangeCm1", new[] { 9000.0, 10500.0 });
                double t0 = 100e-12, t1 = 800e-12, L = 10.0;
                var cmd = FidDiagnostics.Run(O("air", air, "lengthM", L, "windowS", 2e-9, "pulse", O("centerWavelengthM", Lam, "durationFwhmS", 100e-15, "energyJ", Pe), "windowsS", JsonValue.FromMatrix(new[] { new[] { t0, t1 } }), "byMolecule", false));
                double ec = cmd.GetArray("windows")[0].AsObject().GetDouble("energyJ", 0);
                var env = O("air", Clone(air).Set("applyToGaps", true));
                var so = O("format", "ultrafast-system", "version", 2, "name", "t", "environment", env, "elements", new JsonArray(new JsonValue[] { O("id", "g", "type", "gap", "lengthM", L) }));
                var ro = O("format", "ultrafast-run", "version", 2, "pulse", Gauss(Lam, 100e-15, Pe), "grid", O("tail", O("windowS", 2e-9), "snapCarrier", false));
                var r = Simulation.Run(SystemDescription.FromJson(so), Specs.RunSpec.FromJson(ro));
                var p = r.TailLedger.Composite(r.Output, r.TailAt["end"]);
                var pw = PulseMetrics.TemporalPower(p); var t = p.Grid.Time; double es = 0;
                for (int i = 0; i < pw.Length; i++) if (t[i] >= t0 && t[i] < t1) es += pw[i] * p.Grid.DTime;
                Assert.Greater(es, 0, "the full run rings");
                Assert.Close(es, ec, 0.06, 0, "energy in 100-800 ps: full run vs command");
            }
            finally { File.Delete(file); }
        }

        private static JsonObject Clone(JsonObject o) => JsonValue.Parse(o.ToJson(false)).AsObject();

        [Test]
        public void BadInput_IsRejectedWithAMessageThatSaysWhatToDo()
        {
            string file = WriteLines(Line(Nu0, 1e-21, 1.5));
            try
            {
                var air = Air(file);
                string msg = "";
                try { FidDiagnostics.Run(Request(air, 1.0, 100e-12, "windowsS", new[] { new[] { 10e-12, 90e-12 } })); } catch (JsonException e) { msg = e.Message; }
                Assert.True(msg.Contains("enlarge windowS"), "a window that reaches the grid edge says to enlarge windowS");
                Assert.Throws<JsonException>(() => FidDiagnostics.Run(Request(air, -1.0, 100e-12)), "negative length");
            }
            finally { File.Delete(file); }
        }
    }
}
