// CoatingThermalTests.cs -- the steady heating of a coated mirror (Physics/CoatingThermal.cs, the coatings.thermal command, coating.nonlinear.thermal).
// References: M. Lax, J. Appl. Phys. 48, 3919 (1977) (temperature under a Gaussian beam); Farsi et al., J. Appl. Phys. 111, 043101 (2012), eq. (2)
// (half-space thermoelastic response, prefactor); Navier's equations of linear thermoelasticity with a traction-free surface, checked here directly.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: thermal effect of a mirror")]
    public class CoatingThermalTests
    {
        private const double Cl = PhysicalConstants.SpeedOfLightMPerS, Lam = 1030e-9, W = 1e-3, P = 3.0, Kappa = 1.38, Alpha = 0.52e-6, Nu = 0.16;
        private static readonly double Wc = 2 * Math.PI * Cl / Lam;

        [Test(Category = "coatings", Reference = "steady temperature of a half-space under a Gaussian flux: dT(r) = dT0 e^-x I0(x), x = r^2 / w^2, dT0 = P / (sqrt(2 pi) kappa w) (Gradshteyn 6.618.1; Lax 1977), against the quadrature of the Hankel integral", Tolerance = "1e-6 relative")]
        public void SurfaceTemperature_HasTheClosedFormOfTheHankelIntegral()
        {
            double dT0 = CoatingThermal.SurfaceRiseK(P, Kappa, W);
            Assert.Close(P / (Math.Sqrt(2 * Math.PI) * Kappa * W), dT0, 1e-14, 0, "dT0");
            foreach (double r in new[] { 0.0, 0.3, 1.0, 2.0, 3.0 })
                Assert.Close(dT0 * CoatingThermal.Shape(r * r), CoatingThermal.HankelSurfaceRiseK(r * W, W, P, Kappa), 1e-6, 0, "r = " + r + " w");
            Assert.Close(CoatingThermal.Shape(50), CoatingThermal.Shape(50.000001), 1e-7, 0, "series and asymptotic form join");
        }

        [Test(Category = "coatings", Reference = "half-space thermoelastic bulge h(0) - h(r) = ((1 + nu) alpha P / (4 pi kappa)) Ein(2 r^2 / w^2) against the quadrature of its Hankel integral; near the axis a convex mirror of radius pi kappa w^2 / ((1 + nu) alpha P)", Tolerance = "1e-8 (quadrature), 1e-6 (near axis)")]
        public void Bulge_HasTheClosedForm_TheNearAxisRadius_AndScalesAsOnePlusPoisson()
        {
            foreach (double r in new[] { 0.2, 0.7, 1.0, 2.0, 3.0 })
                Assert.Close(CoatingThermal.HankelBulgeHeightM(r * W, W, P, Kappa, Alpha, Nu), CoatingThermal.BulgeHeightM(r * W, W, P, Kappa, Alpha, Nu), 1e-8, 0, "r = " + r + " w");
            double rr = 1e-4 * W, h = CoatingThermal.BulgeHeightM(rr, W, P, Kappa, Alpha, Nu);
            Assert.Close((1 + Nu) * Alpha * P * rr * rr / (2 * Math.PI * Kappa * W * W), h, 1e-6, 0, "near the axis");
            Assert.Close(rr * rr / (2 * CoatingThermal.BulgeRadiusM(W, P, Kappa, Alpha, Nu)), h, 1e-6, 0, "as a sphere");
            Assert.Close((1 + 0.3) / (1 + Nu), CoatingThermal.BulgeHeightM(W, W, P, Kappa, Alpha, 0.3) / CoatingThermal.BulgeHeightM(W, W, P, Kappa, Alpha, Nu), 1e-15, 0, "exactly 1 + nu");
        }

        // J0 and J1 by their power series (arguments below 4 here)
        private static double Bess(int n, double x)
        {
            double term = n == 0 ? 1 : x / 2, sum = term;
            for (int k = 1; k < 40; k++) { term *= -x * x / 4 / (k * (k + n)); sum += term; }
            return sum;
        }

        [Test(Category = "coatings", Reference = "Navier's equations of thermoelasticity, mu lap u + (lambda + mu) grad div u = (3 lambda + 2 mu) alpha grad T, and no traction on the surface, for the half-space field (Goodier potential plus a Papkovich-Neuber field) behind the bulge formula, by finite differences", Tolerance = "1e-6 of the largest term")]
        public void HalfSpaceField_SatisfiesNavierAndAFreeSurface()
        {
            const double k = 1, q = 1, kappa = 1, alpha = 1, nu = 0.17, mu = 1;
            double lambda = 2 * mu * nu / (1 - 2 * nu), m = (1 + nu) * alpha / (1 - nu), thermal = (3 * lambda + 2 * mu) * alpha;
            double c = -m * q / (2 * kappa * k * k), b = 2 * mu * c, d = -2 * (1 - nu) * b / k;
            double T(double r, double z) => q / (kappa * k) * Math.Exp(-k * z) * Bess(0, k * r);
            double Phi(double z) => c * z * Math.Exp(-k * z);
            double PhiZ(double z) => c * (1 - k * z) * Math.Exp(-k * z);
            double Psi(double z) => (z * b + d) * Math.Exp(-k * z);
            double PsiZ(double z) => (b - k * (z * b + d)) * Math.Exp(-k * z);
            double Ur(double r, double z) => -k * Bess(1, k * r) * (Phi(z) - Psi(z) / (2 * mu));
            double Uz(double r, double z) => Bess(0, k * r) * (PhiZ(z) + (4 * (1 - nu) * b * Math.Exp(-k * z) - PsiZ(z)) / (2 * mu));

            const double h = 2e-3;
            double D(Func<double, double> f, double x) => (-f(x + 2 * h) + 8 * f(x + h) - 8 * f(x - h) + f(x - 2 * h)) / (12 * h);
            double D2(Func<double, double> f, double x) => (-f(x + 2 * h) + 16 * f(x + h) - 30 * f(x) + 16 * f(x - h) - f(x - 2 * h)) / (12 * h * h);
            double Div(double r, double z) => D(x => Ur(x, z), r) + Ur(r, z) / r + D(y => Uz(r, y), z);
            double Lap(Func<double, double, double> f, double r, double z) => D2(x => f(x, z), r) + D(x => f(x, z), r) / r + D2(y => f(r, y), z);

            foreach (double r in new[] { 0.4, 1.1, 2.5 })
            {
                foreach (double z in new[] { 0.1, 0.7, 2.0 })
                {
                    double er = mu * (Lap(Ur, r, z) - Ur(r, z) / (r * r)) + (lambda + mu) * D(x => Div(x, z), r) - thermal * D(x => T(x, z), r);
                    double ez = mu * Lap(Uz, r, z) + (lambda + mu) * D(y => Div(r, y), z) - thermal * D(y => T(r, y), z);
                    Assert.Less(Math.Max(Math.Abs(er), Math.Abs(ez)) / (thermal * q / kappa), 1e-6, "Navier at r = " + r + ", z = " + z);
                }
                double szz = lambda * Div(r, 0) + 2 * mu * D(y => Uz(r, y), 0) - thermal * T(r, 0);
                double srz = mu * (D(y => Ur(r, y), 0) + D(x => Uz(x, 0), r));
                Assert.Less(Math.Max(Math.Abs(szz), Math.Abs(srz)) / (thermal * q / (kappa * k)), 1e-6, "traction-free surface at r = " + r);
            }
            // the surface displacement the bulge integral uses: u_z = -(1 + nu) alpha q / (kappa k^2) towards the beam
            Assert.Close(-(1 + nu) * alpha * q / (kappa * k * k), Uz(0, 0), 1e-14, 0, "surface displacement");
        }

        private static JsonObject StackJson(double nHigh = 2.1, double nLow = 1.45)
        {
            var layers = new JsonArray(Enumerable.Range(0, 15).Select(i => (JsonValue)(i % 2 == 0
                ? O("name", "H", "n", nHigh, "k", 2e-5, "thicknessM", Lam / (4 * 2.1)) : O("name", "L", "n", nLow, "k", 1e-6, "thicknessM", Lam / (4 * 1.45)))).ToArray());
            return O("incident", 1.0, "substrate", "FusedSilica", "layers", layers);
        }

        private static JsonObject Request(double aoi = 0)
            => O("stack", StackJson(), "wavelengthM", Lam, "aoiDeg", aoi, "beamRadiusM", W, "averagePowerW", 200.0, "dnDTPerK", O("H", 1.7e-5, "L", 9.6e-6),
                 "filmConductivityWPerMK", O("H", 0.4, "L", 1.0));

        [Test(Category = "coatings", Reference = "the power absorbed per layer is the difference of the Poynting flux across it and sums to 1 - R - T; the series rise is q sum d / kappa", Tolerance = "1e-12 relative")]
        public void Command_LayerPowersSumToTheAbsorptance_AndTheSeriesRiseIsExact()
        {
            foreach (double aoi in new[] { 0.0, 45.0 })
            {
                var res = ThermalCommands.Thermal(Request(aoi));
                var layers = res.GetArray("layers").Select(x => x.AsObject()).ToList();
                double a = res.GetDouble("absorptance", 0);
                var fs = Stack.FromJson(StackJson());
                var st = ThinFilm.Evaluate(Wc, aoi * Math.PI / 180, 1.0, ThinFilm.ComplexIndex(fs.Substrate, Wc), fs.Layers);
                Assert.Close(1 - Math.Pow(st.Rs.Magnitude, 2) - Math.Pow(st.Ts.Magnitude, 2), a, 1e-12, 1e-15, "absorptance");
                Assert.Close(200 * a, layers.Sum(x => x.GetDouble("absorbedPowerW", 0)), 1e-12, 0, "layers sum");
                double p = 200 * a, resistance = layers.Select((x, l) => x.GetDouble("thicknessM", 0) / (l % 2 == 0 ? 0.4 : 1.0)).Sum();
                Assert.Close(resistance * 2 * p / (Math.PI * W * W), res.GetDouble("filmSeriesTemperatureRiseK", 0), 1e-12, 0, "series rise");
                Assert.Close(p / (Math.Sqrt(2 * Math.PI) * 1.38 * W), res.GetDouble("surfaceTemperatureRiseK", 0), 1e-12, 0, "substrate from the catalogue");
                Assert.Close(Math.PI * 1.38 * W * W / (1.16 * 0.52e-6 * p), res.GetDouble("thermalBulgeRadiusM", 0), 1e-12, 0, "bulge radius");
                Assert.True(res.GetArray("materialValues").Any(x => x.AsObject().GetString("status", "") == "unverified"), "catalogue values are listed with their status");
            }
        }

        private static (CoatingThermalSegment Seg, FilmStack Stack) Segment(bool dndt, bool bulge)
        {
            var st = Stack.FromJson(StackJson());
            var fs = new FilmStack { Incident = st.Incident, Substrate = st.Substrate, Layers = st.Layers, LayerNames = st.LayerNames };
            var spec = O("dnDTPerK", dndt ? O("H", 1.7e-5, "L", 9.6e-6) : O("H", 0.0, "L", 0.0));
            var data = CoatingThermalData.Resolve(fs, spec, "test", null);
            return (new CoatingThermalSegment { Stack = fs, Data = data, ThetaRad = 0, ExtraAbsorbedPowerW = 2.0, Bulge = bulge }, fs);
        }

        private static PulseField Pulse(TransverseProfile profile = null)
        {
            var grid = FrequencyGrid.Create(64, 8e-15, Wc);
            var ax = new Complex[grid.N]; var ay = new Complex[grid.N];
            for (int i = 0; i < grid.N; i++) ax[i] = Math.Exp(-Math.Pow((i - 32) / 6.0, 2)) * 1e-6;
            return new PulseField(grid, ax, ay, 1e6) { Profile = profile };
        }

        private static readonly double[] Basis = { 1, 0, 0, 1 };

        [Test(Category = "coatings", Reference = "definition: the change in a run is that of a layer index override dn = (dn/dT) dT0, dT0 the surface temperature rise; the first-order effective path of the thermal lens is the phase change of the reflection", Tolerance = "1e-13 relative (field), 2e-2 (first-order phase)")]
        public void StaticChange_EqualsALayerIndexOverride()
        {
            var (seg, fs) = Segment(true, false);
            var values = new Dictionary<string, double>();
            var host = new CoreSegmentHost("m", new object(), values, new List<string>(), new List<string>());
            var p = Pulse();
            var q = seg.Run(p, Basis, W, host, out _);
            double dT0 = CoatingThermal.SurfaceRiseK(values["thermalAbsorbedPowerW"], 1.38, W);
            var changed = Stack.FromJson(StackJson(2.1 + 1.7e-5 * dT0, 1.45 + 9.6e-6 * dT0));
            Complex R(double w, IReadOnlyList<FilmLayer> l) => ThinFilm.Evaluate(w, 0, 1.0, ThinFilm.ComplexIndex(fs.Substrate, w), l).Rs;
            for (int i = 0; i < p.Grid.N; i += 4)
            {
                double w = p.Grid.OmegaAbsolute[i];
                Complex expected = p.Ax[i] * R(w, changed.Layers), got = q.Ax[i] * R(w, fs.Layers);
                Assert.Less((expected - got).Magnitude / expected.Magnitude, 1e-13, "bin " + i);
            }
            double phase = (R(Wc, changed.Layers) / R(Wc, fs.Layers)).Phase;
            double f = values["thermalLensFocalLengthM"], k = Wc / Cl;
            Assert.Close(phase, k * W * W / (2 * f), 2e-2, 0, "phi0 = k w^2 / (2 f)");
            Console.WriteLine("  dT0 " + dT0.ToString("G4") + " K, phase " + phase.ToString("G6") + " rad, k w^2 / 2f " + (k * W * W / (2 * f)).ToString("G6"));
        }

        [Test(Category = "coatings", Reference = "the thermoelastic mirror is convex (the centre moves towards the beam): on a carried profile the reflected phase is that of the sag h(r) - h(0) in the engine's mirror sign, +k r^2 / R near the axis (a diverging wave), and the dn/dT screen follows e^-x I0(x)", Tolerance = "1e-14 (screen), 1e-4 (curvature)")]
        public void OnACarriedProfile_TheBulgeAndTheLensArePhaseScreens()
        {
            var basis = new CartesianBasis(64, 1, 4 * W, 1);
            var grid = Pulse().Grid;
            var prof = TransverseOps.FromShape(basis, null, W, W, double.PositiveInfinity, _ => 1.0, new[] { grid.OmegaAbsolute[32] }, "src");
            var (seg, fs) = Segment(false, true);
            var values = new Dictionary<string, double>();
            var host = new CoreSegmentHost("m", new object(), values, new List<string>(), new List<string>());
            var q = seg.Run(Pulse(prof), Basis, W, host, out double radius);
            double power = values["thermalAbsorbedPowerW"];
            var sag = new double[basis.M];
            for (int m = 0; m < basis.M; m++) sag[m] = -CoatingThermal.BulgeHeightM(basis.Radius[m], W, power, 1.38, 0.52e-6, 0.16);
            var expected = prof.Clone();
            FaceScreen.Apply(expected, sag, _ => 1.0, _ => 1.0, true, 1.0);
            for (int m = 0; m < basis.M; m++) Assert.Less((q.Profile.Data[m] - expected.Data[m]).Magnitude, 1e-14 * prof.Data.Max(v => v.Magnitude), "point " + m);
            int c = 32, n1 = 33;
            double dphi = (q.Profile.Data[n1] / q.Profile.Data[c]).Phase, x = basis.X[n1], k = prof.Omega[0] / Cl;
            double xx = 2 * x * x / (W * W);
            Assert.Close(2 * k * CoatingThermal.BulgeHeightM(x, W, power, 1.38, 0.52e-6, 0.16), dphi, 1e-10, 0, "phase of the sag, positive: diverging");
            Assert.Close(k * x * x / radius * (1 - xx / 4 + xx * xx / 18), dphi, 1e-4, 0, "near the axis k r^2 / R");

            // the dn/dT screen: phi(r) - phi(0) = phi0 (e^-x I0(x) - 1); its second-moment (weighted least squares in r^2) focal length against f = k w^2 / (2 phi0)
            var (lens, _) = Segment(true, false);
            var v2 = new Dictionary<string, double>();
            var q2 = lens.Run(Pulse(prof), Basis, W, new CoreSegmentHost("m", new object(), v2, new List<string>(), new List<string>()), out _);
            double phi0 = Wc / Cl * W * W / (2 * v2["thermalLensFocalLengthM"]);
            double s = 0, sx = 0, sg = 0, sxx = 0, sxg = 0;
            for (int m = 0; m < basis.M; m++)
            {
                double u = basis.X[m] * basis.X[m] / (W * W), i = Math.Exp(-2 * u);
                double g = (q2.Profile.Data[m] / prof.Data[m]).Phase;
                Assert.Close(phi0 * (CoatingThermal.Shape(u) - 1), g, 1e-9, 1e-12, "screen at point " + m);
                s += i; sx += i * u; sg += i * g; sxx += i * u * u; sxg += i * u * g;
            }
            double slope = (sxg - sx * sg / s) / (sxx - sx * sx / s);
            Console.WriteLine("  second-moment focal length / near-axis focal length (one transverse axis): " + (-phi0 / slope).ToString("G4"));
            Assert.Greater(-phi0 / slope, 1.0, "the Gaussian-weighted lens is weaker than the near-axis one");
        }

        private static FilmStack Film(double k, double dnFilm)
        {
            var st = Stack.FromJson(O("incident", 1.0, "substrate", "FusedSilica", "layers", A(O("name", "F", "n", 1.45 + dnFilm, "k", k, "thicknessM", 5e-6))));
            return new FilmStack { Incident = st.Incident, Substrate = st.Substrate, Layers = st.Layers, LayerNames = st.LayerNames };
        }

        [Test(Category = "coatings", Reference = "1-D steady conduction of a flux q(r) = 2 P / (pi w^2) e^(-2 r^2 / w^2) through a film much thinner than w: with all the heat entering at the top the temperature is linear across the film, so its mean is q d / (2 kappa) above the substrate surface; dn = (dn/dT) (dT0 e^-x I0(x) + q(r) d / (2 kappa))", Tolerance = "1e-13 (field), 1e-9 (screen and focal length)")]
        public void FilmDominated_TheIndexChangeHasTheSeriesRiseAndItsRadialShape()
        {
            // 5 um at 1 W/mK, 1 W, w = 0.5 mm on diamond (2000 W/mK): the film rise (6.4 K mean, 12.7 K at the top) dwarfs the substrate rise (0.40 K)
            const double w = 0.5e-3, power = 1.0, d = 5e-6, dndt = 1e-5, kSub = 2000;
            double dT0 = power / (Math.Sqrt(2 * Math.PI) * kSub * w), film = 2 * power / (Math.PI * w * w) * d / 2;
            Assert.Greater(film, 10 * dT0, "film-dominated");
            var fs = Film(0, 0);
            var data = CoatingThermalData.Resolve(fs, O("dnDTPerK", dndt, "filmConductivityWPerMK", 1.0, "substrateConductivityWPerMK", kSub), "test", null);
            var seg = new CoatingThermalSegment { Stack = fs, Data = data, ThetaRad = 0, ExtraAbsorbedPowerW = power, Bulge = false };
            var basis = new CartesianBasis(64, 1, 4 * w, 1);
            var prof = TransverseOps.FromShape(basis, null, w, w, double.PositiveInfinity, _ => 1.0, new[] { Pulse().Grid.OmegaAbsolute[32] }, "src");
            var values = new Dictionary<string, double>();
            var p = Pulse(prof);
            var q = seg.Run(p, Basis, w, new CoreSegmentHost("m", new object(), values, new List<string>(), new List<string>()), out _);

            var hot = Film(0, dndt * (dT0 + film));
            Complex R(double om, FilmStack s) => ThinFilm.Evaluate(om, 0, 1.0, ThinFilm.ComplexIndex(s.Substrate, om), s.Layers).Rs;
            for (int i = 0; i < p.Grid.N; i += 4)
            {
                double om = p.Grid.OmegaAbsolute[i];
                Complex expected = p.Ax[i] * R(om, hot), got = q.Ax[i] * R(om, fs);
                Assert.Less((expected - got).Magnitude / expected.Magnitude, 1e-13, "bin " + i);
            }

            // the reflected phase is linear in dn: the effective path of the layer at the carrier, per unit index change
            double path = CoatingNonlinearity.Weights(fs.Incident, fs.Substrate, fs.Layers, new double[1], 0, false, Wc, new[] { Wc }, null, 1).LayerPathM[0];
            double om0 = prof.Omega[0], phiSub = om0 / Cl * path * dndt * dT0, phiFilm = om0 / Cl * path * dndt * film;
            for (int m = 0; m < basis.M; m++)
            {
                double u = basis.X[m] * basis.X[m] / (w * w);
                double expected = phiSub * (CoatingThermal.Shape(u) - 1) + phiFilm * (Math.Exp(-2 * u) - 1);
                Assert.Close(expected, (q.Profile.Data[m] / prof.Data[m]).Phase, 1e-9, 1e-12, "screen at point " + m);
            }
            double k = Wc / Cl;
            Assert.Close(k * w * w / (2 * Wc / Cl * path * dndt * (dT0 + 2 * film)), values["thermalLensFocalLengthM"], 1e-9, 0, "near-axis focal length");

            var res = ThermalCommands.Thermal(O("stack", O("incident", 1.0, "substrate", "FusedSilica", "layers", A(O("name", "F", "n", 1.45, "thicknessM", d))),
                "wavelengthM", Lam, "beamRadiusM", w, "averagePowerW", 0.0, "extraAbsorbedPowerW", power, "dnDTPerK", dndt, "filmConductivityWPerMK", 1.0, "substrateConductivityWPerMK", kSub));
            Assert.Close(dT0 + film, res.GetArray("layers").First().AsObject().GetDouble("temperatureRiseK", 0), 1e-12, 0, "command: layer temperature");
            Assert.Close(values["thermalLensFocalLengthM"], res.GetDouble("thermalLensFocalLengthM", 0), 1e-9, 0, "command: focal length");
            Assert.Close((R(Wc, hot) / R(Wc, fs)).Phase, res.GetDouble("phaseChangeRad", 0), 1e-12, 0, "command: phase change");
        }

        [Test(Category = "coatings", Reference = "1-D steady conduction with a uniform source in the upper of two films and none in the lower: mean rise of the absorbing film d1 P / (3 kappa1) + d2 P / kappa2 and of the lower one d2 P / (2 kappa2) with all of P crossing it, times 2 / (pi w^2)", Tolerance = "1e-14")]
        public void FilmRise_FollowsWhereTheHeatIsAbsorbed()
        {
            var st = Stack.FromJson(O("incident", 1.0, "substrate", "FusedSilica", "layers",
                A(O("name", "A", "n", 2.1, "thicknessM", 2e-6), O("name", "B", "n", 1.45, "thicknessM", 3e-6))));
            var fs = new FilmStack { Incident = st.Incident, Substrate = st.Substrate, Layers = st.Layers, LayerNames = st.LayerNames };
            var data = CoatingThermalData.Resolve(fs, O("filmConductivityWPerMK", O("A", 0.5, "B", 1.5), "substrateConductivityWPerMK", 1.38), "test", null);
            var rise = data.FilmRiseK(fs, new[] { 0.7, 0.0 }, 0, W);
            double r1 = 2e-6 / 0.5, r2 = 3e-6 / 1.5, flux = 2 * 0.7 / (Math.PI * W * W);
            Assert.Close(flux * (r1 / 3 + r2), rise[0], 1e-14, 0, "absorbing film");
            Assert.Close(flux * r2 / 2, rise[1], 1e-14, 0, "film below");
        }

        private static JsonObject MirrorSystem(JsonObject thermal)
        {
            var spec = O("n2M2PerW", 0.0, "beamRadiusM", W); spec.Set("thermal", thermal);
            var mirrorCoat = O("kind", "stack", "layers", StackJson()["layers"]); mirrorCoat.Set("nonlinear", spec);
            var sys = O("format", "ultrafast-system", "version", 2, "name", "hot mirror");
            sys.Set("elements", A(O("id", "m", "type", "mirror", "before", "Vacuum", "after", "FusedSilica", "coating", mirrorCoat),
                O("id", "g", "type", "gap", "lengthM", 1.0, "material", "Vacuum")));
            return sys;
        }

        private static RunResult Run(JsonObject thermal, double? repRate = 1e8)
        {
            var pulse = Gauss(Lam, 200e-15, 2e-6);
            if (repRate != null) pulse.Set("repRateHz", repRate.Value);
            return Go(Systems.SystemDescription.FromJson(MirrorSystem(thermal)), Spec(pulse, O("inputBeam", O("kind", "gaussian", "w0M", W))));
        }

        [Test(Category = "coatings", Reference = "definition: in a run the mirror books the absorbed power, reports the temperature, the convex radius and the thermal lens, and the tracked beam leaves it diverging; the catalogue values used are listed as unverified", Tolerance = "1e-9 (budget)")]
        public void InARun_TheMirrorHeats_BulgesAndSpreadsTheTrackedBeam()
        {
            var thermal = O("dnDTPerK", O("H", 1.7e-5, "L", 9.6e-6), "extraAbsorbedPowerW", 5.0);
            var r = Run(thermal);
            var rec = r.Records.First(x => x.Id == "m");
            double p = rec.Values["thermalAbsorbedPowerW"];
            Assert.Greater(p, 5.0, "linear absorption plus the extra power");
            Assert.Close(Math.PI * 1.38 * W * W / (1.16 * 0.52e-6 * p), rec.Values["thermalBulgeRadiusM"], 1e-12, 0, "radius");
            Assert.Close(p / (Math.Sqrt(2 * Math.PI) * 1.38 * W), rec.Values["thermalTemperatureRiseK"], 1e-12, 0, "temperature (no film conductivity)");
            Assert.Close(rec.EnergyInJ, rec.EnergyOutJ + rec.LossJ.Values.Sum(), 1e-9, 0, "budget");
            var cold = Run(O("dnDTPerK", 0.0, "bulge", false));
            double hot = r.Records.First(x => x.Id == "g").Values["trackedBeamRadiusXM"], flat = cold.Records.First(x => x.Id == "g").Values["trackedBeamRadiusXM"];
            Console.WriteLine("  P " + p.ToString("G4") + " W, R " + rec.Values["thermalBulgeRadiusM"].ToString("G4") + " m, beam after 1 m " + hot.ToString("G6") + " against " + flat.ToString("G6") + " m");
            Assert.Greater(hot, flat, "a convex mirror spreads the beam");
            Assert.True(r.SummaryJson().ToJson(false).Contains("thermalExpansionPerK"), "the catalogue value is in the summary");
        }

        private static Exception Refusal(Action a)
        {
            try { a(); } catch (Exception e) { return e; }
            throw new AssertionException("expected a refusal");
        }

        [Test(Category = "coatings", Reference = "errors: no repetition rate; a face in transmission", Tolerance = "message")]
        public void WithoutARepetitionRate_OrOnAFace_ItIsRefused()
        {
            var e = Refusal(() => Run(O("dnDTPerK", 0.0), null));
            Assert.True(e.Message.Contains("needs the pulse's repRateHz"), e.Message);
            var coat = O("kind", "stack", "layers", StackJson()["layers"]); coat.Set("nonlinear", O("thermal", O("dnDTPerK", 0.0)));
            var sys = O("format", "ultrafast-system", "version", 2, "name", "face");
            sys.Set("elements", A(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "faces", O("front", O("coating", coat)))));
            var e2 = Refusal(() => Go(Systems.SystemDescription.FromJson(sys), Spec(Gauss(Lam, 200e-15, 1e-6))));
            Assert.True(e2.Message.Contains("not on a face in transmission"), e2.Message);
        }
    }
}
