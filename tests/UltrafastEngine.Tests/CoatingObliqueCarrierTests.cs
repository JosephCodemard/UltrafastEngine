// CoatingObliqueCarrierTests.cs -- the Level 1.5 parts of a nonlinear coating with s and p light at oblique incidence (core CoatingNonlinearSegment):
// carriers (CoatingCarrierResponse with the fields of s and of p) and a time-varying layer index (CoatingLayerModulation). Films are isotropic and the
// carriers change a scalar permittivity, U_s is perpendicular to U_p, so the intensities add at every depth and each component is read out with its
// own field.
//
// References: additivity of a one-photon density below depletion; the 2x2 transfer matrix of the changed stack (Abeles) for a change present when the
// pulse arrives; the 4x4 transfer matrix of Berreman (J. Opt. Soc. Am. 62, 502 (1972)) with the scalar Drude permittivity of the carriers, sliced in
// depth, for the first-order carrier term of a long (quasi-static) pulse.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: carriers and time-varying layers with s and p light at oblique incidence")]
    public class CoatingObliqueCarrierTests
    {
        private const double Lam = 1030e-9, Area = 1e-8;
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        private static JsonObject StackJson() => CoatingTwoPolarisationTests.QwStack();
        private static FilmStack Stack() => FilmStack.FromJson(StackJson(), n => MaterialLibrary.BuiltIn(n), "stack");

        private static CoatingNonlinearSegment Segment(double aoiDeg, bool isP, JsonObject carriers)
        {
            var s = Stack();
            return new CoatingNonlinearSegment
            {
                Stack = () => s, N2 = O("value", 0.0), Carriers = carriers, AoiDeg = aoiDeg, IsP = isP, Key = "test " + aoiDeg + " " + carriers.ToString(),
                Area = p => Tuple.Create(Area, "the test")
            };
        }

        private static PulseField Run(CoatingNonlinearSegment seg, PulseField p, out Dictionary<string, double> values)
        {
            values = new Dictionary<string, double>();
            var host = new CoreSegmentHost("m", null, values, new List<string>(), new List<string>());
            return seg.Run(p, host, null, 1, false, out _);
        }

        /// <summary>A Gaussian pulse linear at 45 deg: equal x and y (the segment's s and p).</summary>
        private static PulseField Pulse(double fwhm, double energyJ, int n, double window)
        {
            var pulse = Gauss(Lam, fwhm, energyJ);
            pulse.Set("polarization", O("angleDeg", 45.0, "ellipticity", 0.0));
            return Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Spec(pulse, O("grid", O("auto", false, "n", n, "windowS", window)))).Output;
        }

        [Test(Category = "coatings", Reference = "one-photon carriers far below depletion are linear in the intensity, and U_s . U_p = 0: the density of s and p light together at 30 deg is the sum of the densities of s alone and of p alone", Tolerance = "1e-10 relative")]
        public void OnePhotonDensity_OfSAndPTogether_IsTheSumOfEachAlone()
        {
            var c = O("material", "H", "order", 1, "sigmaK", 1e-11, "neutralDensityM3", 2e28);
            var p = Pulse(100e-15, 2e-10, 2048, 4e-12);
            var zero = new Complex[p.Ax.Length];
            Run(Segment(30, false, c), p, out var both);
            Run(Segment(30, false, c), p.WithSpectrum(p.Ax, zero), out var s);
            Run(Segment(30, true, c), p.WithSpectrum(p.Ay, zero), out var pp);
            double sum = s["peakCarrierDensityM3"] + pp["peakCarrierDensityM3"];
            Console.WriteLine($"    density: both {both["peakCarrierDensityM3"]:E6}, s {s["peakCarrierDensityM3"]:E6}, p {pp["peakCarrierDensityM3"]:E6}");
            Assert.Less(both["peakCarrierDensityM3"] / 2e28, 1e-10, "below depletion");
            Assert.Greater(Math.Abs(s["peakCarrierDensityM3"] / pp["peakCarrierDensityM3"] - 1), 0.05, "s and p differ at 30 deg");
            Assert.Close(sum, both["peakCarrierDensityM3"], 1e-10, 0, "sum");
        }

        [Test(Category = "coatings", Reference = "a change of the layer index present when the pulse arrives is the transfer matrix of the changed stack (Abeles), diag(r_s' / r_s, r_p' / r_p) in the s-p frame, at 45 deg with s and p light", Tolerance = "1e-12")]
        public void LayerChangePresentAtTheArrival_IsTheTransferMatrixRatioForSAndP()
        {
            const double dn = 0.01, lam = 1030e-9;
            JsonArray Layers(double nH) => new JsonArray(Enumerable.Range(0, 13).Select(i => (JsonValue)(i % 2 == 0
                ? O("n", nH, "thicknessM", lam / (4 * 2.1), "name", "H") : O("n", 1.46, "thicknessM", lam / (4 * 1.46), "name", "L"))).ToArray());
            var sys = Sys(
                O("id", "pre", "type", "delay", "delayS", 1e-9),
                O("id", "M1", "type", "mirror", "before", "Air", "after", "FusedSilica", "aoiDeg", 45.0, "planeOfIncidenceDeg", 0.0,
                    "coating", O("kind", "stack", "name", "hr", "layers", Layers(2.1))));
            var pulse = Gauss(lam, 100e-15, 1e-9);
            pulse.Set("polarization", O("angleDeg", 45.0, "ellipticity", 0.0));
            var rule = O("target", "element:M1", "property", "index", "mode", "add", "layer", "H",
                "model", O("kind", "expression", "expr", "d*step(t_lab - 5e-10)", "params", O("d", dn)));
            var a = Go(sys, Spec(pulse, O("physics", O("nonlinear", false))));
            var b = Go(sys, Spec(pulse, O("physics", O("nonlinear", false), "overrides", A(rule))));
            var s0 = FilmStack.FromJson(O("incident", "Air", "substrate", "FusedSilica", "layers", Layers(2.1)), n => MaterialLibrary.BuiltIn(n), "ref");
            var s1 = FilmStack.FromJson(O("incident", "Air", "substrate", "FusedSilica", "layers", Layers(2.1 + dn)), n => MaterialLibrary.BuiltIn(n), "ref");
            var g = a.Output.Grid;
            double peak = a.Output.Ax.Max(z => z.Magnitude), worst = 0, differ = 0;
            for (int k = 0; k < g.N; k++)
            {
                if (a.Output.Ax[k].Magnitude < 1e-3 * peak) continue;
                double w = g.OmegaAbsolute[k];
                var e0 = ThinFilm.Evaluate(w, Math.PI / 4, ThinFilm.ComplexIndex(s0.Incident, w), ThinFilm.ComplexIndex(s0.Substrate, w), s0.Layers);
                var e1 = ThinFilm.Evaluate(w, Math.PI / 4, ThinFilm.ComplexIndex(s1.Incident, w), ThinFilm.ComplexIndex(s1.Substrate, w), s1.Layers);
                // plane of incidence at 0 deg: x is s, y is p
                worst = Math.Max(worst, (b.Output.Ax[k] / a.Output.Ax[k] - e1.Rs / e0.Rs).Magnitude);
                worst = Math.Max(worst, (b.Output.Ay[k] / a.Output.Ay[k] - e1.Rp / e0.Rp).Magnitude);
                differ = Math.Max(differ, (e1.Rp / e0.Rp - e1.Rs / e0.Rs).Magnitude);
            }
            Console.WriteLine($"    |ratio - TMM| {worst:E2}; s and p differ by {differ:E2}");
            Assert.Greater(differ, 1e-4, "s and p change differently");
            Assert.Less(worst, 1e-12, "ratio");
        }

        [Test(Category = "coatings", Reference = "quasi-static Berreman 4x4 transfer matrix (J. Opt. Soc. Am. 62, 502 (1972)) of the stack with the Drude permittivity of the one-photon carriers of the s and p standing waves, 100 slices per H layer, over the pulse's band: the reflected change of a 40 ps pulse at its peak, 30 deg", Tolerance = "1e-3 of the change")]
        public void CarrierChange_OfSAndPTogether_EqualsTheBerremanMatrixOfTheCarrierPermittivity()
        {
            const double sigma = 4e-5, rhoN = 2e28, deg = 30, fwhm = 40e-12;
            var c = O("material", "H", "order", 1, "sigmaK", sigma, "neutralDensityM3", rhoN, "frequencyResolved", false, "absorption", false);
            var p = Pulse(fwhm, 4e-8, 4096, 160e-12);
            var o = Run(Segment(deg, false, c), p, out var values);
            var g = p.Grid; var st = Stack(); double wc = g.ReportOmega, theta = deg * Math.PI / 180, xi = Math.Sin(theta);
            var ax = p.TemporalAx(); var ay = p.TemporalAy();
            int i0 = 0; for (int i = 1; i < ax.Length; i++) if (ax[i].Magnitude > ax[i0].Magnitude) i0 = i;
            // the time integral of each component's power up to the peak (trapezoid)
            double es = 0, ep = 0;
            for (int i = 1; i <= i0; i++)
            {
                es += 0.5 * g.DTime * (ax[i].Magnitude * ax[i].Magnitude + ax[i - 1].Magnitude * ax[i - 1].Magnitude);
                ep += 0.5 * g.DTime * (ay[i].Magnitude * ay[i].Magnitude + ay[i - 1].Magnitude * ay[i - 1].Magnitude);
            }
            var ss = ThinFilmFields.Solve(st.Incident, st.Substrate, st.Layers, wc, xi, false);
            var sp = ThinFilmFields.Solve(st.Incident, st.Substrate, st.Layers, wc, xi, true);
            var plasma = ThinLayerSegment.Plasma(O("order", 1, "sigmaK", sigma, "layerIndex", 2.1), wc, "test");
            var d = new List<double>(); var eps = new List<Complex[,]>(); var eps0 = new List<Complex[,]>();
            Complex[,] Iso(Complex e) => new[,] { { e, 0, 0 }, { 0, e, 0 }, { 0, 0, e } };
            double rhoMax = 0;
            for (int l = 0; l < st.Layers.Count; l++)
            {
                double n = st.Layers[l].Material.IndexAt(wc), th = st.Layers[l].ThicknessM;
                int slices = st.LayerNames[l] == "H" ? 100 : 1;
                for (int q = 0; q < slices; q++)
                {
                    double y = th * (1 - (q + 0.5) / slices);   // from the layer bottom; slices run from the incident side
                    var (bs, _) = ss.Layers[l].At(y); var (bp, cp) = sp.Layers[l].At(y);
                    double s0 = Math.Cos(theta);
                    var ez = s0 * xi / (sp.Layers[l].Nc * sp.Layers[l].Nc) * cp;
                    double isS = bs.Magnitude * bs.Magnitude, isPp = s0 * s0 * bp.Magnitude * bp.Magnitude + ez.Magnitude * ez.Magnitude;
                    double rho = st.LayerNames[l] == "H" ? sigma * rhoN * n * (isS * es + isPp * ep) / Area : 0;
                    rhoMax = Math.Max(rhoMax, rho);
                    var drude = plasma.Drude(rho, wc, n);
                    double nn = n + drude.Re;
                    d.Add(th / slices); eps0.Add(Iso(n * n)); eps.Add(Iso(nn * nn));
                }
            }
            double smax = p.Ax.Max(z => z.Magnitude);
            var rx = new Complex[g.N]; var ry = new Complex[g.N];
            var e0 = eps0.ToArray(); var e1 = eps.ToArray(); var dd = d.ToArray();
            for (int k = 0; k < g.N; k++)
            {
                if (p.Ax[k].Magnitude < 1e-7 * smax) { rx[k] = p.Ax[k]; ry[k] = p.Ay[k]; continue; }
                double w = g.OmegaAbsolute[k];
                var a = Berreman4x4.Solve(1.0, 1.45, xi, w / C, e0, dd); var b = Berreman4x4.Solve(1.0, 1.45, xi, w / C, e1, dd);
                rx[k] = p.Ax[k] * b.Rss / a.Rss; ry[k] = p.Ay[k] * b.Rpp / a.Rpp;
            }
            var refX = SpectralTransform.FreqToTime(rx)[i0] / ax[i0] - 1; var refY = SpectralTransform.FreqToTime(ry)[i0] / ay[i0] - 1;
            var gotX = o.TemporalAx()[i0] / ax[i0] - 1; var gotY = o.TemporalAy()[i0] / ay[i0] - 1;
            Console.WriteLine($"    s: {gotX} ref {refX} ({(gotX - refX).Magnitude / refX.Magnitude:E2}); p: {gotY} ref {refY} ({(gotY - refY).Magnitude / refY.Magnitude:E2}); peak density {rhoMax:E2}, carrier change {values["coatingCarrierChange"]:E2}");
            Assert.Less((gotX - refX).Magnitude / refX.Magnitude, 1e-3, "s");
            Assert.Less((gotY - refY).Magnitude / refY.Magnitude, 1e-3, "p");
        }
    }
}
