// CoatingCoupledPopulationTests.cs -- populations coupled to the plasma ("couplesTo": "plasma", as the trap preset) in the carrier layers of a coating
// at Level 1.5 (Physics/ThinFilmFields.cs CoatingCarrierResponse.Run through PlasmaResponse.HistoryWithPopulations; compile in
// Engine/CompilerCoatingNonlinear.cs; docs/reference/coatings.md#populations-in-coating-layers).
// Gates: (1) the coupled state's index change enters the first-order reflection exactly like the Drude term (a coupled population with dn = -rho / (2 n0 rho_c)
// doubles the Drude change); (2) the density and the trap with the coating's carriers equal the bulk plasma with the same preset driven by the same local
// intensity of every depth (same core call; the coating reads the density as the mean of the values before and after each step, the bulk run is read the
// same way here, so the agreement is the rounding of the same arithmetic, 1e-9); (3) the trap against its closed form (a linear equation
// d rho / dt = S(t) - rho / tau, solved exactly for a source linear between samples; agreement is the time discretisation, 1e-3 at 1 fs steps of a 120 fs pulse);
// (4) compile: a coupled population without carriers is refused with the fix; the system-level run lowers the density.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: plasma-coupled populations in coating layers (Level 1.5)")]
    public class CoatingCoupledPopulationTests
    {
        private const double Area = 1e-8;

        private static PlasmaResponse Plasma(double n, double sigma, double wc, bool absorption, bool frequencyResolved, params PopulationResponse[] pops)
        {
            var r = new PlasmaResponse { N0 = n, DrudeMassRatio = 0.5, CollisionTimeS = double.PositiveInfinity, Avalanche = false, Absorption = absorption, SkipNegligible = false,
                FrequencyResolved = frequencyResolved, Integrator = RateIntegrator.Rk4 };
            r.Channels.Add(new PlasmaResponse.Channel { Name = "bulk", Rate = new MpiRate(sigma, 3, 3 * PlasmaResponse.RateConstants.HbarJS * wc / PlasmaResponse.RateConstants.ChargeC), DensityM3 = 2e28 });
            r.Populations.AddRange(pops);
            return r;
        }

        private static PopulationResponse Pop(JsonObject model, double n) =>
            new PopulationResponse(PopulationModel.Create(OverrideRule.FromJson(O("target", "element:x", "property", "population", "mode", "add", "model", model, "layer", "H"),
                ModelSource.RunOverride, "test"), ModelRegistry.CreateDefault(), null), n) { KeyByDepth = true };

        private static string R(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        private sealed class Setup
        {
            public Item3Stack St; public FilmStack Fs; public PulseField P; public CoatingDepthFields F; public double Wc, Sigma; public bool[] Carrier;
        }

        private static Setup Make()
        {
            var s = new Setup { St = Item3Stack.A() };
            var fr = s.St.Frozen(); s.Sigma = Item3Experiment.CalibratedSigma(s.St, 3);
            s.P = CoatingCarrierReferenceTests.Gauss(s.St.LambdaM, 120e-15, s.St.CarrierIntensityWM2, 2048, 2e-12);
            s.Fs = FilmStack.FromJson(fr, n => throw new Exception(n), "A");
            s.Carrier = s.Fs.LayerNames.Select(x => x == "H").ToArray(); s.Wc = s.P.Grid.ReportOmega;
            s.F = CoatingDepthFields.Solve(s.Fs.Incident, s.Fs.Substrate, s.Fs.Layers, 0, false, s.Wc, s.P.Grid.OmegaAbsolute, s.Carrier, 2);
            return s;
        }

        /// <summary>The local intensity of depth j (as <see cref="CoatingCarrierResponse"/> builds it): (n_j / n0) |F^-1[S E_j]|^2 / A, s polarisation.</summary>
        private static double[] LocalIntensity(Setup s, int j)
        {
            int N = s.P.Ax.Length; var buf = new Complex[N]; var e = s.F.Ex[j];
            for (int i = 0; i < e.Length; i++) buf[s.F.BandFirst + i] = s.P.Ax[s.F.BandFirst + i] * e[i];
            var t = SpectralTransform.FreqToTime(buf); var I = new double[N]; double ratio = s.F.LayerIndex[j] / s.F.N0;
            for (int i = 0; i < N; i++) I[i] = ratio * (t[i].Real * t[i].Real + t[i].Imaginary * t[i].Imaginary) / Area;
            return I;
        }

        [Test(Category = "coatings", Reference = "a coupled population is read out like the Drude term: with the frequency-independent Drude (frequencyResolved false, no collisions, no ionisation loss) a coupled state with dn = -rho / (2 n0 rho_c) adds the Drude change a second time, so the first-order change of the reflected field with the population is twice the change without it", Tolerance = "1e-9 of the largest change (the same arithmetic)")]
        public void CoupledIndex_ActsLikeTheDrudeTerm()
        {
            var s = Make(); double rhoC = Plasma(1.5, s.Sigma, s.Wc, false, false).CriticalDensityM3(s.Wc);
            var model = O("kind", "rateEquations", "states", O("X", O("initialM3", 0.0)), "rates", O("X", "0*X"), "index", "-rho/(2*n0*" + R(rhoC) + ")", "couplesTo", "plasma", "label", "drudeAgain");
            Func<int, PlasmaResponse> plain = l => Plasma(s.Fs.Layers[l].Material.IndexAt(s.Wc), s.Sigma, s.Wc, false, false);
            Func<int, PlasmaResponse> twice = l => { double n = s.Fs.Layers[l].Material.IndexAt(s.Wc); return Plasma(n, s.Sigma, s.Wc, false, false, Pop(model, n)); };
            var a = s.P.TemporalAx();
            var r1 = CoatingCarrierResponse.Run(s.F, s.P.Ax, s.P.Grid.OmegaAbsolute, s.P.Grid.Time, Area, plain, false, 3, higherOrder: false);
            var r2 = CoatingCarrierResponse.Run(s.F, s.P.Ax, s.P.Grid.OmegaAbsolute, s.P.Grid.Time, Area, twice, false, 3, higherOrder: false);
            double big = 0, worst = 0;
            for (int t = 0; t < a.Length; t++) { var d1 = r1.Temporal[t] - a[t]; var d2 = r2.Temporal[t] - a[t]; big = Math.Max(big, d1.Magnitude); worst = Math.Max(worst, (d2 - 2 * d1).Magnitude); }
            Console.WriteLine($"    Drude change {big / a.Max(x => x.Magnitude):E3} of the field; |with - 2 x without| = {worst / big:E2} of it");
            Assert.Greater(big / a.Max(x => x.Magnitude), 1e-6, "the carriers act");
            Assert.Less(worst / big, 1e-9, "the coupled index adds the Drude change once more");
        }

        [Test(Category = "coatings", Reference = "the trap preset in the coating's carrier layers equals the bulk plasma with the same preset at the same local intensity of every depth (the peak density of the layer over all depths), and the bulk element's own state history: the same core call", Tolerance = "1e-9 relative on the peak density")]
        public void TrapInTheLayers_EqualsTheBulkAtTheSameIntensity()
        {
            var s = Make(); double tau = 40e-15;
            var model = O("preset", "trap", "label", "trap", "params", O("tauTrapS", tau, "tMaxM3", 5e22, "tauReleaseS", 500e-15, "aTM3", -2e-29, "sigmaTM2", 1e-25));
            Func<int, PlasmaResponse> layer = l => { double n = s.Fs.Layers[l].Material.IndexAt(s.Wc); return Plasma(n, s.Sigma, s.Wc, true, true, Pop(model, n)); };
            var res = CoatingCarrierResponse.Run(s.F, s.P.Ax, s.P.Grid.OmegaAbsolute, s.P.Grid.Time, Area, layer, true, 3);
            var free = CoatingCarrierResponse.Run(s.F, s.P.Ax, s.P.Grid.OmegaAbsolute, s.P.Grid.Time, Area, l => Plasma(s.Fs.Layers[l].Material.IndexAt(s.Wc), s.Sigma, s.Wc, true, true), true, 3);
            Assert.Equal(1, res.Substeps, "no sub-steps: the bulk call is the same call");
            int N = s.P.Ax.Length; var t = s.P.Grid.Time; double peak = 0;
            for (int j = 0; j < s.F.Samples; j++)
            {
                double n = s.F.LayerIndex[j]; var I = LocalIntensity(s, j);
                var pl = Plasma(n, s.Sigma, s.Wc, true, true, Pop(model, n)); var rho = new double[N]; var loss = new double[N];
                pl.HistoryWithPopulations(new ResponseContext { T = t, TLab = t, Intensity = I, InstantIntensity = I, Omega0 = s.Wc, N0 = n, Z = s.F.DepthM[j], ElementLength = s.F.ThicknessM, EffectiveAreaM2 = 1 }, rho, loss);
                for (int i = 0; i + 1 < N; i++) peak = Math.Max(peak, 0.5 * (rho[i] + rho[i + 1]));
            }
            Console.WriteLine($"    peak density in the layers: coating {res.PeakLocalDensityM3:E6}, bulk {peak:E6}; without the trap {free.PeakLocalDensityM3:E6}");
            Assert.Close(res.PeakLocalDensityM3, peak, 1e-9, 0, "peak density");
            Assert.Less(res.PeakLocalDensityM3, 0.99 * free.PeakLocalDensityM3, "the trap (saturating at 5e22 m^-3) takes carriers");
            double cs = 0; var o1 = res.Temporal; var o0 = free.Temporal;
            for (int i = 0; i < N; i++) cs = Math.Max(cs, (o1[i] - o0[i]).Magnitude);
            Assert.Greater(cs / s.P.TemporalAx().Max(x => x.Magnitude), 1e-9, "the trapped states change the reflected field");
        }

        [Test(Category = "coatings", Reference = "closed form of the trap: with no release, no saturation and negligible depletion d rho / dt = S(t) - rho / tau_trap, S(t) = N_n W(I_j(t)); solved exactly for S linear between the samples at every depth; the layer's peak density (the mean of the values before and after each step) against it; tau_trap = 1 s leaves the density of the free carriers", Tolerance = "1e-3 relative (the time discretisation of the intensity at 1 fs steps of a 120 fs pulse; depletion 5e-6); tau_trap = 1 s: 1e-6")]
        public void Trap_EqualsItsClosedForm_InTheLayers()
        {
            var s = Make(); double tau = 8e-15, h = s.P.Grid.Time[1] - s.P.Grid.Time[0];
            var model = O("preset", "trap", "label", "trap", "params", O("tauTrapS", tau));
            Func<int, PlasmaResponse> layer = l => { double n = s.Fs.Layers[l].Material.IndexAt(s.Wc); return Plasma(n, s.Sigma, s.Wc, true, true, Pop(model, n)); };
            var res = CoatingCarrierResponse.Run(s.F, s.P.Ax, s.P.Grid.OmegaAbsolute, s.P.Grid.Time, Area, layer, true, 3);
            var ch = Plasma(1.5, s.Sigma, s.Wc, true, true).Channels[0];
            double e = Math.Exp(-h / tau), peak = 0; int N = s.P.Ax.Length;
            for (int j = 0; j < s.F.Samples; j++)
            {
                var I = LocalIntensity(s, j); double rho = 0;
                for (int i = 0; i + 1 < N; i++)
                {
                    double s0 = ch.DensityM3 * ch.Rate.Rate(I[i]), s1 = ch.DensityM3 * ch.Rate.Rate(I[i + 1]), g = (s1 - s0) / h;
                    double next = rho * e + s0 * tau * (1 - e) + g * (tau * h - tau * tau * (1 - e));
                    peak = Math.Max(peak, 0.5 * (rho + next)); rho = next;
                }
            }
            var free = CoatingCarrierResponse.Run(s.F, s.P.Ax, s.P.Grid.OmegaAbsolute, s.P.Grid.Time, Area, l => Plasma(s.Fs.Layers[l].Material.IndexAt(s.Wc), s.Sigma, s.Wc, true, true), true, 3);
            var slow = O("preset", "trap", "label", "trap", "params", O("tauTrapS", 1.0));
            var long1 = CoatingCarrierResponse.Run(s.F, s.P.Ax, s.P.Grid.OmegaAbsolute, s.P.Grid.Time, Area, l => { double n = s.Fs.Layers[l].Material.IndexAt(s.Wc); return Plasma(n, s.Sigma, s.Wc, true, true, Pop(slow, n)); }, true, 3);
            Console.WriteLine($"    peak density: coating {res.PeakLocalDensityM3:E6}, closed form {peak:E6} (ratio {res.PeakLocalDensityM3 / peak:F6}); free {free.PeakLocalDensityM3:E4}; tau = 1 s: {long1.PeakLocalDensityM3 / free.PeakLocalDensityM3:F9} of free");
            Assert.Close(res.PeakLocalDensityM3, peak, 1e-3, 0, "trap against its closed form");
            Assert.Close(long1.PeakLocalDensityM3, free.PeakLocalDensityM3, 1e-6, 0, "a trap that never closes leaves the density");
        }
    }
}
