using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>
    /// The measuredField element (Engine/MeasuredField.cs): a measured spectrum, a phase and an energy replace the beam at any point.
    /// The acceptance test (roadmap MB2) injects a run's own spectrum and phase at an element and requires the downstream result to be
    /// reproduced to 1e-9; the chirp phase is checked against pulse.chirp and the analytic chirped-Gaussian duration.
    /// </summary>
    [TestArea("measuredField element: measured spectrum, phase and energy injected at any point")]
    public class MeasuredFieldTests
    {
        private const double Lam = 1030e-9, Tau = 100e-15, N2 = 2.5e-20, Area = 1e-8, L = 0.01;
        private static double Gamma => N2 * W(Lam) / (C * Area);

        /// <summary>Two Kerr plates (B about 2 rad each), self-steepening on, with optional elements between and before them.</summary>
        private static SystemDescription Plates(JsonObject before = null, JsonObject between = null)
        {
            var els = new System.Collections.Generic.List<JsonValue>();
            if (before != null) els.Add(before);
            els.Add(O("id", "b1", "type", "bulk", "material", "flat", "lengthM", L, "beam", O("kind", "constant", "areaM2", Area)));
            if (between != null) els.Add(between);
            els.Add(O("id", "b2", "type", "bulk", "material", "flat", "lengthM", L, "beam", O("kind", "constant", "areaM2", Area)));
            var s = O("format", "ultrafast-system", "version", 1, "name", "two plates", "materials", O("flat", FlatMaterial(N2)));
            s.Set("elements", new JsonArray(els.ToArray()));
            return SystemDescription.FromJson(s);
        }

        private static RunSpec Run(JsonObject pulse) => Spec(pulse, O("grid", O("auto", false, "n", 1024, "windowS", 3e-12), "physics", O("selfSteepening", true)));
        private static JsonObject Input(double gddS2 = 0) =>
            O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", Tau, "peakPowerW", 2.0 / (Gamma * L), "chirp", O("gddS2", gddS2));

        /// <summary>A field exported as a user would: wavelength (m), intensity per unit wavelength |A|^2 / lambda^2, unwrapped phase of Ax.</summary>
        private static (double[] Wl, double[] I, double[] Ph) Export(PulseField f)
        {
            var w = f.Grid.OmegaAbsolute;
            var wl = w.Select(x => 2 * Math.PI * C / x).ToArray();
            var I = Enumerable.Range(0, w.Length).Select(i => (f.Ax[i].Magnitude * f.Ax[i].Magnitude + f.Ay[i].Magnitude * f.Ay[i].Magnitude) / (wl[i] * wl[i])).ToArray();
            var ph = PhaseUnwrap.Unwrap(f.Ax.Select(z => z.Phase).ToArray());
            return (wl, I, ph);
        }

        /// <summary>max |A - B| / max |A| over both polarisations.</summary>
        private static double FieldDifference(PulseField a, PulseField b)
        {
            double mx = 0, d = 0;
            for (int i = 0; i < a.Grid.N; i++)
            {
                mx = Math.Max(mx, Math.Max(a.Ax[i].Magnitude, a.Ay[i].Magnitude));
                d = Math.Max(d, Math.Max((a.Ax[i] - b.Ax[i]).Magnitude, (a.Ay[i] - b.Ay[i]).Magnitude));
            }
            return d / mx;
        }

        [Test(Category = "measured", Reference = "Self-consistency (roadmap MB2 acceptance): a run's own spectrum and phase injected mid-system reproduce its downstream output", Tolerance = "1e-9")]
        public void OwnSpectrumAndPhase_InjectedBetweenKerrPlates_ReproduceTheOutput()
        {
            var a = Go(Plates(), Run(Input()));
            Assert.Greater(a.Records.Sum(r => r.BIntegralRad), 3.0, "nonlinear enough that a phase error would show");
            var (wl, I, ph) = Export(a.At["b1"]);
            var m = O("id", "m", "type", "measuredField", "spectrum", O("wavelengthsM", wl, "intensity", I, "phaseRad", ph));
            var b = Go(Plates(between: m), Run(Input()));
            Assert.False(b.Compiled.Notes.Concat(b.Records.SelectMany(r => r.Notes)).Any(n => n.Contains("merged")), "no rows merged by the cleaning");
            double diff = FieldDifference(a.Output, b.Output);
            Assert.Less(diff, 1e-9, "output field reproduced: max |dA| / max |A| = " + diff.ToString("G3", CultureInfo.InvariantCulture));
            var rec = b.Records.First(r => r.Id == "m");
            Assert.Less(Math.Abs(rec.LossJ.TryGetValue("measuredField", out var lj) ? lj : 0), 1e-9 * rec.EnergyInJ, "energy kept (simulated energy)");
        }

        [Test(Category = "measured", Reference = "Self-consistency (roadmap MB2): a retrieval-style phase CSV and a separate spectrum reproduce the output", Tolerance = "1e-9")]
        public void OwnSpectrumAndPhaseFromACsvFile_ReproduceTheOutput()
        {
            var a = Go(Plates(), Run(Input()));
            var (wl, I, ph) = Export(a.At["b1"]);
            string dir = Path.Combine(Path.GetTempPath(), "uf-measuredfield-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string csv = Path.Combine(dir, "retrieved_spectrum.csv");
                File.WriteAllLines(csv, new[] { "wavelength_nm,intensity,phase_rad" }.Concat(Enumerable.Range(0, wl.Length).Select(i =>
                    (wl[i] * 1e9).ToString("R", CultureInfo.InvariantCulture) + "," + I[i].ToString("R", CultureInfo.InvariantCulture) + "," + ph[i].ToString("R", CultureInfo.InvariantCulture))));
                var m = O("id", "m", "type", "measuredField", "spectrum", O("wavelengthsM", wl, "intensity", I), "phase", "file", "phaseData", O("csv", csv));
                var b = Go(Plates(between: m), Run(Input()));
                Assert.Less(FieldDifference(a.Output, b.Output), 1e-9, "output reproduced from the CSV phase");
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test(Category = "measured", Reference = "Self-consistency (roadmap MB2): measuredField first in the system is an initial condition", Tolerance = "1e-9")]
        public void AsFirstElement_ItIsTheInitialCondition()
        {
            var a = Go(Plates(), Run(Input(gddS2: 1500e-30)));
            var (wl, I, ph) = Export(a.At["input"]);
            double e = a.Input.TotalEnergyJ();
            // the run's own pulse is a different one (transform-limited, half the power): the element replaces it
            var other = Input(); other.Set("peakPowerW", 1.0 / (Gamma * L));
            var m = O("id", "m", "type", "measuredField", "spectrum", O("wavelengthsM", wl, "intensity", I, "phaseRad", ph), "energyJ", e);
            var b = Go(Plates(before: m), Run(other));
            Assert.Less(FieldDifference(a.Output, b.Output), 1e-9, "same output as the chirped input pulse");
        }

        [Test(Category = "measured")]
        public void EverythingSimulated_ReturnsTheArrivingFieldUnchanged_ForAnEllipticalBeam()
        {
            var p = Input(); p.Set("polarization", O("angleDeg", 30.0, "ellipticity", 0.4));
            var a = Go(Plates(), Run(p));
            var b = Go(Plates(between: O("id", "m", "type", "measuredField")), Run(p));
            Assert.Less(FieldDifference(a.At["b1"], b.At["m"]), 1e-14, "identity at the element (round-off only)");
            Assert.Less(FieldDifference(a.Output, b.Output), 1e-11, "output (round-off grown by the second Kerr plate)");
        }

        [Test(Category = "measured")]
        public void MeasuredAmplitude_WithSimulatedPhase_KeepsThePhaseAndThePolarisation()
        {
            var p = Input(); p.Set("polarization", O("angleDeg", 30.0, "ellipticity", 0.4));
            var a = Go(Sys(O("id", "m", "type", "probe")), Run(p));
            // a flat-top measured spectrum over 1020-1040 nm
            var wl = Enumerable.Range(0, 201).Select(i => (1020 + 0.1 * i) * 1e-9).ToArray();
            var I = wl.Select(l => 1.0).ToArray();
            var b = Go(Sys(O("id", "m", "type", "measuredField", "spectrum", O("wavelengthsM", wl, "intensity", I), "phase", "simulated", "energyJ", 2e-9)), Run(p));
            var fin = a.Output; var fout = b.Output;
            Assert.Close(2e-9, fout.TotalEnergyJ(), 1e-12, 0, "energy set");
            int checkedBins = 0;
            for (int i = 0; i < fin.Grid.N; i++)
            {
                double lam = 2 * Math.PI * C / fin.Grid.OmegaAbsolute[i];
                if (lam < 1021e-9 || lam > 1039e-9) { if (lam < 1019e-9 || lam > 1041e-9) Assert.Less(fout.Ax[i].Magnitude + fout.Ay[i].Magnitude, 1e-30, "no light outside the measured band"); continue; }
                if (fin.Ax[i].Magnitude < 1e-6 * fin.Ax.Max(z => z.Magnitude)) continue;
                // the same Jones vector (ratio Ay / Ax) and the same phase of Ax
                var rin = fin.Ay[i] / fin.Ax[i]; var rout = fout.Ay[i] / fout.Ax[i];
                Assert.Less((rin - rout).Magnitude, 1e-9 * Math.Max(1, rin.Magnitude), "polarisation kept");
                Assert.Less(Math.Abs(Math.IEEERemainder(fout.Ax[i].Phase - fin.Ax[i].Phase, 2 * Math.PI)), 1e-9, "phase kept");
                checkedBins++;
            }
            Assert.Greater(checkedBins, 10, "bins checked");
            Assert.True(b.Records.First(r => r.Id == "m").LossJ.ContainsKey("measuredField"), "energy change booked");
        }

        [Test(Category = "measured", Reference = "Chirped Gaussian: tau_out = tau sqrt(1 + (4 ln2 GDD / tau^2)^2) (Diels & Rudolph, Ultrashort Laser Pulse Phenomena, 2nd ed., eq. 2.29)", Tolerance = "1e-9 against pulse.chirp, 0.5 % against the formula")]
        public void ChirpPhase_EqualsPulseChirp_AndGivesTheAnalyticDuration()
        {
            double gdd = 3000e-30;
            var grid = O("grid", O("auto", false, "n", 4096, "windowS", 8e-12));
            var tl = Gauss(Lam, Tau, 1e-9); var chirped = Gauss(Lam, Tau, 1e-9); chirped.Set("chirp", O("gddS2", gdd));
            var a = Go(Sys(O("id", "p", "type", "probe")), Spec(chirped, grid));
            var b = Go(Sys(O("id", "m", "type", "measuredField", "phase", "chirp", "chirp", O("gddFs2", 3000.0))), Spec(tl, grid));
            Assert.Less(FieldDifference(a.Output, b.Output), 1e-9, "same field as pulse.chirp (same sign)");
            double expected = Tau * Math.Sqrt(1 + Math.Pow(4 * Math.Log(2) * gdd / (Tau * Tau), 2));
            double fwhm = PulseMetrics.Fwhm(b.Output.Grid.Time, PulseMetrics.TemporalPower(b.Output));
            Assert.Close(expected, fwhm, 0.005, 0, "chirped duration");
        }

        [Test(Category = "measured")]
        public void FlatPhase_WithDelay_CompressesAndShiftsThePulse()
        {
            var grid = O("grid", O("auto", false, "n", 4096, "windowS", 8e-12));
            var chirped = Gauss(Lam, Tau, 1e-9); chirped.Set("chirp", O("gddS2", 3000e-30));
            var b = Go(Sys(O("id", "m", "type", "measuredField", "phase", "flat", "delayS", 400e-15)), Spec(chirped, grid));
            double fwhm = PulseMetrics.Fwhm(b.Output.Grid.Time, PulseMetrics.TemporalPower(b.Output));
            Assert.Close(Tau, fwhm, 0.005, 0, "transform limit");
            Assert.Close(400e-15, TemporalCentroid(b.Output), 0, 1e-16, "positive delayS: later");
        }

        [Test(Category = "measured", Reference = "Chirped Gaussian, analytic spectral phase GDD dw^2/2 + TOD dw^3/6 plus a 1.5 ps group delay, sampled on a coarse non-uniform wavelength axis", Tolerance = "1e-4 of the peak field")]
        public void PhaseFile_OnACoarseWavelengthAxis_WithALargeGroupDelay_IsInterpolatedFaithfully()
        {
            // the data rows (0.25 nm, uniform in wavelength) are not grid points and the phase steps by several rad between rows
            double gdd = 2000e-30, tod = 20000e-45, tg = 1.5e-12, w0 = W(Lam);
            var grid = O("grid", O("auto", false, "n", 8192, "windowS", 8e-12));
            var reference = Gauss(Lam, Tau, 1e-9); reference.Set("chirp", O("gddS2", gdd, "todS3", tod)); reference.Set("delayS", tg);
            var a = Go(Sys(O("id", "p", "type", "probe")), Spec(reference, grid));
            var wl = Enumerable.Range(0, 321).Select(i => (990 + 0.25 * i) * 1e-9).ToArray();
            var ph = wl.Select(l => { double x = W(l) - w0; return gdd * x * x / 2 + tod * x * x * x / 6 + tg * x; }).ToArray();
            var m = O("id", "m", "type", "measuredField", "phase", "file", "phaseData", O("wavelengthsM", wl, "phaseRad", ph));
            var b = Go(Sys(m), Spec(Gauss(Lam, Tau, 1e-9), grid));
            // the reference's delay is built in time (a constant carrier phase differs): compare up to one global phase
            Complex ov = Complex.Zero; for (int i = 0; i < a.Output.Grid.N; i++) ov += Complex.Conjugate(b.Output.Ax[i]) * a.Output.Ax[i];
            var rot = Complex.FromPolarCoordinates(1, ov.Phase);
            double diff = FieldDifference(a.Output, b.Output.WithSpectrum(b.Output.Ax.Select(z => z * rot).ToArray(), b.Output.Ay));
            Assert.Less(diff, 1e-4, "field from the interpolated phase: " + diff.ToString("G3", CultureInfo.InvariantCulture));
        }

        [Test(Category = "measured")]
        public void FlatPhase_OnTwoOrthogonallyPolarisedBands_FlattensBoth()
        {
            // x band at 1000 nm and y band at 1060 nm, equal energy, each chirped: no dominant polarisation projects on the y band
            var grid = O("grid", O("auto", false, "n", 4096, "windowS", 8e-12));
            var px = Gauss(1000e-9, Tau, 1e-9); px.Set("chirp", O("gddS2", 2000e-30));
            var fx = Go(Sys(O("id", "p", "type", "probe")), Spec(px, grid)).Output;
            // the y band: a Gaussian spectrum at 1060 nm with -2000 fs^2, written on the same grid, peak equal to the x band's
            double wy = W(1060e-9), sw = 0.441 * 2 * Math.PI / Tau / (2 * Math.Sqrt(Math.Log(2))), pk = fx.Ax.Max(z => z.Magnitude);
            var ay = fx.Grid.OmegaAbsolute.Select(w => { double x = w - wy; return Complex.FromPolarCoordinates(pk * Math.Exp(-x * x / (2 * sw * sw)), -2000e-30 * x * x / 2); }).ToArray();
            var both = fx.WithSpectrum(fx.Ax, ay);
            var mf = MeasuredFieldElement.FromJson(null, "flat", null, null, null, double.NaN, double.NaN, 0, null, "test");
            var q = mf.Apply(both, new System.Collections.Generic.List<string>());
            // where one band dominates (the other below 1e-6 of it) the bin's polarisation is pure: its spectral phase must be flat. Each
            // component keeps the arriving x-y phase relation of the dominant polarisation, a constant per band, so the spread is checked (set by the 1e-6 admixture of the other band, divided by the projection of the dominant polarisation on the band)
            double peak = q.Ax.Concat(q.Ay).Max(z => z.Magnitude);
            var phx = new System.Collections.Generic.List<double>(); var phy = new System.Collections.Generic.List<double>();
            for (int i = 0; i < q.Grid.N; i++)
            {
                if (q.Ax[i].Magnitude > 1e-3 * peak && q.Ay[i].Magnitude < 1e-6 * q.Ax[i].Magnitude) phx.Add(q.Ax[i].Phase);
                if (q.Ay[i].Magnitude > 1e-3 * peak && q.Ax[i].Magnitude < 1e-6 * q.Ay[i].Magnitude) phy.Add(q.Ay[i].Phase);
            }
            Assert.True(phx.Count > 10 && phy.Count > 10, "both bands checked: " + phx.Count + ", " + phy.Count);
            double Spread(System.Collections.Generic.List<double> v) => v.Max(x => Math.Abs(Math.IEEERemainder(x - v[0], 2 * Math.PI)));
            Assert.Less(Spread(phx), 1e-4, "flat phase in the x band");
            Assert.Less(Spread(phy), 1e-4, "flat phase in the y band");
        }

        [Test(Category = "measured")]
        public void InconsistentPhaseSettings_AreErrors()
        {
            var grid = O("grid", O("auto", false, "n", 1024, "windowS", 3e-12));
            Assert.Throws<Exception>(() => Go(Sys(O("id", "m", "type", "measuredField", "phase", "chirp")), Spec(Gauss(Lam, Tau, 1e-9), grid)), "chirp mode without a chirp");
            Assert.Throws<Exception>(() => Go(Sys(O("id", "m", "type", "measuredField", "phase", "file")), Spec(Gauss(Lam, Tau, 1e-9), grid)), "file mode without phase data");
            Assert.Throws<Exception>(() => Go(Sys(O("id", "m", "type", "measuredField", "phase", "flat", "chirp", O("gddS2", 1e-27))), Spec(Gauss(Lam, Tau, 1e-9), grid)), "a chirp with another mode");
        }
    }
}
