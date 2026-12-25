// CarrierFrameTests.cs -- the co-moving frame follows the pulse carrier, not the lattice centre (WP P9).
//
// With grid.snapCarrier (the default) the lattice centre sits on a multiple of the frequency step, up to half a step from the
// requested carrier, while the pulse is built at the requested carrier. Linear terms remove the group delay at the pulse carrier
// (FrequencyGrid.FrameOmega), so a dispersive pulse no longer drifts by GDD x (carrier - centre) across the window.
//
//   class CarrierFrameTests
//     FundamentalSoliton_TenFs_OnTheDefaultGrid_StaysCentredAndKeepsItsShape()   N = 1 soliton, 5 L_D, snapped default grid
//     LinearDispersion_OnASnappedLattice_RemovesTheGroupDelayAtThePulseCarrier()  analytic k(omega): arrival L k1, centroid 0
//     SchulteCell_ThreeBounces_IsIndependentOfSnapCarrier()                       radial Kerr cell, every bin stored: 1e-3
//     GainElement_ArrivalAndCentroid_AreIndependentOfSnapCarrier()                the gain host books the delay it removed
//     DispersionAfterACrystal_KeepsThePulseCentred()                              a crystal's main-colour output keeps the frame

using System;
using System.Linq;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The co-moving frame moves with the group velocity of the pulse carrier on a snapped lattice (WP P9).</summary>
    [TestArea("Grids: the co-moving frame and the carrier")]
    public class CarrierFrameTests
    {
        private static SystemDescription One(JsonObject element, JsonObject materials = null)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "frame");
            if (materials != null) o.Set("materials", materials);
            o.Set("elements", new JsonArray(new JsonValue[] { element }));
            return SystemDescription.FromJson(o);
        }

        /// <summary>A fundamental soliton of the NLSE, |A(z, T)|^2 = P0 sech^2(T / T0) with T0 = 10 fs / 1.7627, beta2 = -20 fs^2/mm,
        /// gamma = 2 /(W km), over 5 dispersion lengths, on the default grid (512 points, snapped carrier: 1550 -> 1541.1 nm, 0.47 of a
        /// step away). Before WP P9 the frame moved with the group velocity at the lattice centre, and the pulse drifted by
        /// beta2 L (omega_r - omega_c) = 1.13 fs, with the sampled peak 0.27 % low. Now its centroid stays at T = 0 (below 1e-3 fs, the
        /// numerical floor of the stepper) and the output equals the analytic sech^2 shape and the unsnapped run.</summary>
        [Test(Reference = "fundamental soliton of the NLSE: |A(z,T)|^2 = P0 sech^2(T/T0), unchanged and centred in the co-moving frame", Tolerance = "centroid 1e-3 fs; shape 1e-4")]
        public void FundamentalSoliton_TenFs_OnTheDefaultGrid_StaysCentredAndKeepsItsShape()
        {
            double lam = 1550e-9, fw = 10e-15, t0 = fw / 1.7627, b2 = -20e-27, gamma = 2e-3;
            double p0 = Math.Abs(b2) / (gamma * t0 * t0), ld = t0 * t0 / Math.Abs(b2);
            var sys = One(O("id", "smf", "type", "fiber", "lengthM", 5 * ld, "betasSkPerM", A(b2), "gamma", gamma, "raman", "none"));
            RunResult Run(bool? snap)
            {
                var extra = O("physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-9));
                if (snap.HasValue) extra.Set("grid", O("snapCarrier", snap.Value));
                return Go(sys, Spec(O("shape", "sech2", "centerWavelengthM", lam, "durationFwhmS", fw, "energyJ", 2 * p0 * t0), extra));
            }
            var r = Run(null);                     // the default grid
            var g = r.Output.Grid;
            double offset = Math.Abs(W(lam) - g.OmegaCenter) / g.DOmega;
            Assert.Greater(offset, 0.3, "the default lattice is snapped away from the carrier (fraction of a step), so the test means something");
            Assert.Close(W(lam), g.ReportOmega, 1e-15, 0, "the requested carrier is the grid's carrier (FrameOmega)");
            double tc = TemporalCentroid(r.Output);
            Assert.Less(Math.Abs(tc), 1e-18, "the soliton stays at T = 0 (before the frame followed the pulse carrier: 1.13 fs)");
            var pw = PulseMetrics.TemporalPower(r.Output);
            double num = 0, den = 0;
            for (int i = 0; i < g.N; i++) { double s = 1 / Math.Cosh(g.Time[i] / t0), d = pw[i] - p0 * s * s; num += d * d; den += p0 * p0 * s * s * s * s; }
            Assert.Less(Math.Sqrt(num / den), 1e-4, "|A|^2 = P0 sech^2(T/T0) after 5 L_D (relative L2)");
            Assert.Close(p0, pw.Max(), 1e-4, 0, "peak power kept (before the frame followed the pulse carrier: 0.27 % low)");
            var u = Run(false);
            var pu = PulseMetrics.TemporalPower(u.Output);
            Assert.Close(pu.Max(), pw.Max(), 1e-5, 0, "snapped and unsnapped lattices give the same peak");
            Assert.Close(TemporalCentroid(u.Output), tc, 0, 1e-18, "and the same position");
        }

        /// <summary>A bulk element of an analytic index, k(omega) = k0 + k1 (omega - w0) + b2 (omega - w0)^2 / 2 with w0 the requested
        /// carrier (800 nm), no nonlinearity, 20 fs Gaussian, default grid (snapped). The group delay at the pulse carrier is L k1
        /// exactly: the reported arrival time is L k1 and the reported GDD is b2 L; the frame removes L k1, so the spectral centroid sitting
        /// at w0 keeps the temporal centroid at T = 0. The lattice-centre frame removed L (k1 + b2 (omega_c - w0)) and left the pulse
        /// b2 L (w0 - omega_c) away.</summary>
        [Test(Reference = "group delay dk/domega = k1 + b2 (omega - w0) of an analytic index: arrival L k1, GDD b2 L, centroid 0", Tolerance = "1e-9 (arrival), 1e-6 (GDD), 1e-4 fs (centroid)")]
        public void LinearDispersion_OnASnappedLattice_RemovesTheGroupDelayAtThePulseCarrier()
        {
            double lam = 800e-9, w0 = W(lam), n0 = 1.45, b2 = 5e-26, L = 0.02;
            var mat = O("custom", O("index", O("kind", "expression", "expr", "c*(k0 + k1*(omega - w0) + 0.5*b2*(omega - w0)^2)/omega",
                "params", O("k0", n0 * w0 / C, "k1", n0 / C, "b2", b2, "w0", w0)), "n2", 0.0));
            var sys = One(O("id", "plate", "type", "bulk", "material", "custom", "lengthM", L, "nonlinear", false), mat);
            var r = Go(sys, Spec(Gauss(lam, 20e-15, 1e-9)));
            var g = r.Output.Grid;
            double offset = (w0 - g.OmegaCenter) / g.DOmega;
            Assert.Greater(Math.Abs(offset), 0.1, "the default lattice is snapped away from the carrier");
            var rec = r.Records[0];
            Assert.Close(L * n0 / C, rec.ArrivalS, 1e-9, 0, "arrival time = L k1, the group delay at the pulse carrier");
            Assert.Close(b2 * L, rec.Own.GddS2, 1e-6, 0, "GDD = b2 L");
            Assert.Close(w0, SpectralCentroid(r.Output), 1e-6, 0, "the spectrum is centred on the requested carrier");
            double tc = TemporalCentroid(r.Output);
            Assert.Less(Math.Abs(tc), 1e-19, "the stretched pulse stays at T = 0 (lattice-centre frame: b2 L (w0 - omega_c) = " + (b2 * L * (w0 - g.OmegaCenter) * 1e15).ToString("G3") + " fs)");
        }

        /// <summary>Three bounces of the Schulte et al. fused-silica multi-pass cell (docs/papers/schulte-2016-mpc-fused-silica: 0.54 m
        /// of air, 26 mm of fused silica, a mirror of 350 mm, 850 fs sech^2 at 1030 nm, 41 uJ) on the radial transverse model, run with
        /// grid.snapCarrier true and false. With every lattice bin of the spectrum stored (spectralSamples large) the two agree in B, in
        /// the peak power and in the RMS bandwidth to 1e-3 (observed below 1e-6). The default 48 stored frequencies sit on different
        /// bins relative to the pulse on the two lattices, so the transverse profile is interpolated differently: that, not the
        /// frame, is the 0.4 % difference of the full 36-bounce cell (limitations.md).</summary>
        [Test(Reference = "invariance: the physics does not depend on where the frequency lattice sits relative to the carrier (Schulte et al., Opt. Lett. 41, 4511 (2016) cell)", Tolerance = "1e-5 (asserted; acceptance 1e-3), arrival 1e-9")]
        public void SchulteCell_ThreeBounces_IsIndependentOfSnapCarrier()
        {
            var tr = O("model", "radial", "points", 64, "radiusM", 1.5e-3, "spectralSamples", 100000);
            var els = new System.Collections.Generic.List<JsonValue>();
            double d = 0.54, R = 0.35, zw = d / 2, w0 = Math.Sqrt(1.03e-6 / Math.PI * Math.Sqrt(d * (2 * R - d)) / 2);
            for (int k = 0; k < 3; k++)
            {
                var air = O("id", "air" + k, "type", "bulk", "material", "Air", "lengthM", d, "transverse", tr);
                if (k == 0) air.Set("beam", O("kind", "gaussian", "w0M", w0, "zWaistM", zw));
                els.Add(air);
                els.Add(O("id", "gl" + k, "type", "bulk", "material", "FusedSilica", "lengthM", 26e-3, "transverse", tr));
                els.Add(O("id", "m" + k, "type", "mirror", "radiusOfCurvatureM", R));
            }
            var o = O("format", "ultrafast-system", "version", 2, "name", "schulte-3");
            o.Set("elements", new JsonArray(els.ToArray()));
            var sys = SystemDescription.FromJson(o);
            RunResult Run(bool snap) => Go(sys, Spec(O("shape", "sech2", "centerWavelengthM", 1030e-9, "durationFwhmS", 850e-15, "energyJ", 375 / 0.91 / 10e6),
                O("grid", O("snapCarrier", snap), "physics", O("selfSteepening", true, "raman", false), "stepper", O("method", "adaptive", "tolerance", 1e-6))));
            var a = Run(true); var b = Run(false);
            Assert.Greater(Math.Abs(a.Output.Grid.OmegaCenter - b.Output.Grid.OmegaCenter) / a.Output.Grid.DOmega, 0.01, "the two lattices differ");
            double ba = a.Records.Sum(x => x.BIntegralRad), bb = b.Records.Sum(x => x.BIntegralRad);
            Assert.Greater(ba, 1.0, "the cell is nonlinear (B > 1 rad)");
            // the acceptance of WP P9 is 1e-3; asserted at 1e-5 so that a hundredfold regression shows (observed below 1e-6)
            Assert.Close(bb, ba, 1e-5, 0, "B-integral");
            Assert.Close(PulseMetrics.Summarize(b.Output).PeakPowerW, PulseMetrics.Summarize(a.Output).PeakPowerW, 1e-5, 0, "peak power");
            Assert.Close(RmsSpectralWidth(b.Output), RmsSpectralWidth(a.Output), 1e-5, 0, "RMS bandwidth");
            Assert.Close(b.FinalArrivalS, a.FinalArrivalS, 1e-9, 0, "arrival time (the frame delay booked at the pulse carrier)");
            Assert.Close(TemporalCentroid(b.Output), TemporalCentroid(a.Output), 0, 1e-17, "output centroid (no drift in the window)");
        }

        /// <summary>A single-pass Yb:YAG gain element (10 mm, weak cw pump) on the default lattice, snapped and unsnapped. The element
        /// removes the host's group delay at the pulse carrier and must book that one: the arrival time and the output centroid do not
        /// depend on where the lattice sits (a booking at the lattice centre is off by GDD x offset, about 1e-5 of the arrival here).</summary>
        [Test(Reference = "invariance: arrival = host group delay at the requested carrier, whatever the lattice", Tolerance = "1e-9 (arrival), 1e-2 fs (centroid)")]
        public void GainElement_ArrivalAndCentroid_AreIndependentOfSnapCarrier()
        {
            var sys = Sys(O("id", "g", "type", "gain", "medium", "Yb:YAG", "lengthM", 0.01, "slices", 4, "modeRadiusM", 0.3e-3, "spm", false,
                            "pump", O("kind", "cw", "powerW", 1.0, "wavelengthM", 940e-9, "radiusM", 0.3e-3)));
            RunResult Run(bool snap) => Go(sys, Spec(Gauss(1030e-9, 30e-15, 1e-12), O("grid", O("snapCarrier", snap))));
            var a = Run(true); var b = Run(false);
            Assert.Greater(Math.Abs(W(1030e-9) - a.Output.Grid.OmegaCenter) / a.Output.Grid.DOmega, 0.1, "the snapped lattice is off the carrier");
            Assert.Close(b.Records[0].ArrivalS, a.Records[0].ArrivalS, 1e-9, 0, "arrival time");
            Assert.Close(TemporalCentroid(b.Output), TemporalCentroid(a.Output), 0, 1e-17, "output centroid (the gain shaping on two lattices: 2e-18 observed)");
        }

        /// <summary>A thin BBO crystal (type I SHG, 1 pJ, so the fundamental passes almost unchanged) whose fundamental goes on, then the
        /// analytic plate of the linear test (GDD 1000 fs^2), on the default snapped lattice. The crystal re-plans the grid; its main
        /// colour keeps the run's frame, so the plate leaves the pulse centroid where the crystal put it (a lattice-centre frame after the
        /// crystal brings back the drift b2 L (w0 - omega_c)).</summary>
        [Test(Reference = "group delay of an analytic index removed at the pulse carrier after a crystal: centroid unchanged by the plate", Tolerance = "1e-3 fs")]
        public void DispersionAfterACrystal_KeepsThePulseCentred()
        {
            double lam = 800e-9, w0 = W(lam), n0 = 1.45, b2 = 5e-26, L = 0.02;
            var mat = O("custom", O("index", O("kind", "expression", "expr", "c*(k0 + k1*(omega - w0) + 0.5*b2*(omega - w0)^2)/omega",
                "params", O("k0", n0 * w0 / C, "k1", n0 / C, "b2", b2, "w0", w0)), "n2", 0.0));
            var o = O("format", "ultrafast-system", "version", 2, "name", "frame", "materials", mat);
            o.Set("elements", new JsonArray(new JsonValue[] {
                O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 20e-6, "cut", "auto", "beam", O("kind", "gaussian", "w0M", 100e-6),
                  "interaction", O("process", "shg", "type", "I"), "output", "fundamental"),
                O("id", "plate", "type", "bulk", "material", "custom", "lengthM", L, "nonlinear", false) }));
            var r = Go(SystemDescription.FromJson(o), Spec(Gauss(lam, 20e-15, 1e-12)));
            var g = r.Output.Grid;
            Assert.Greater(Math.Abs(w0 - g.OmegaCenter) / g.DOmega, 0.1, "the lattice after the crystal is off the carrier");
            Assert.Close(w0, g.FrameOmega, 1e-15, 0, "the frame after the crystal is the requested carrier");
            double before = TemporalCentroid(r.At["x"]), after = TemporalCentroid(r.Output);
            Assert.Close(before, after, 0, 1e-18, "the plate does not move the pulse (lattice-centre frame: " + (b2 * L * (w0 - g.OmegaCenter) * 1e15).ToString("G3") + " fs)");
        }
    }
}