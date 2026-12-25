// CoatingAngleResolvedTests.cs -- the angle-resolved coating factor r(omega, k) on a carried transverse profile (Transverse/AngularCoating.cs,
// run option physics.angleResolvedCoatings).
// References: K. Artmann, Ann. Phys. 437, 87 (1948) (lateral shift of a totally reflected beam); Born and Wolf, Principles of Optics, 1.5.2 and 1.5.4
// (Fresnel coefficients and the phases of total reflection), written out here independently of the engine's characteristic matrices.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: angle-resolved r(omega, k) on the transverse profile")]
    public class CoatingAngleResolvedTests
    {
        private const double Cl = PhysicalConstants.SpeedOfLightMPerS, Lam = 1e-6;
        private static readonly double W0 = 2 * Math.PI * Cl / Lam;

        private static InterfaceTerm Term(double n0, double ns, double theta, string mode, ICoating coat = null)
            => new InterfaceTerm("m", FilmStack.Constant(n0), FilmStack.Constant(ns), coat ?? new StackCoating(null, null), mode, _ => theta, BasisTracker.FromPsi(Math.PI / 2)) { AngleResolved = true };

        /// <summary>A one-dimensional Gaussian beam (p along -x, s along y) at the grid bins <paramref name="bins"/>, with the term's central
        /// coefficients applied, then the angle-resolved factor. Returns the output field of the p (x) or s (y) component at one bin.</summary>
        private static (PulseField Out, PulseField In, CartesianBasis Basis, FrequencyGrid Grid) Beam(InterfaceTerm t, double w, int nx, double halfWidth, double index, bool sLight, params int[] bins)
        {
            var grid = FrequencyGrid.Create(64, 4e-15, W0);
            var b = new CartesianBasis(nx, 1, halfWidth, 1);
            var prof = TransverseOps.FromShape(b, null, w, w, double.PositiveInfinity, _ => index, bins.Select(i => grid.OmegaAbsolute[i]).ToArray(), "src");
            var ax = new Complex[grid.N]; var ay = new Complex[grid.N];
            var ax0 = new Complex[grid.N]; var ay0 = new Complex[grid.N];
            foreach (int i in bins)
            {
                var c = t.Coefficients(grid.OmegaAbsolute[i]);
                bool reflect = t.Mode == "reflect";
                if (sLight) { ay0[i] = 1; ay[i] = reflect ? c.Rs : c.Ts; }
                else { ax0[i] = 1; ax[i] = reflect ? c.Rp : c.Tp; }
            }
            var mid = new PulseField(grid, ax, ay) { Profile = prof };
            var outp = AngularCoating.Apply(mid, t, false, out _, out _);
            return (outp, new PulseField(grid, ax0, ay0) { Profile = prof }, b, grid);
        }

        private static Complex[] Field(PulseField p, FrequencyGrid g, int bin, bool y)
        {
            var at = p.Profile.At(new[] { g.OmegaAbsolute[bin] }, y);
            var a = (y ? p.Ay : p.Ax)[bin];
            return at.Select(v => v * a).ToArray();
        }

        private static double Centroid(Complex[] e, CartesianBasis b)
        {
            double s = 0, sx = 0;
            for (int m = 0; m < b.M; m++) { double i = e[m].Real * e[m].Real + e[m].Imaginary * e[m].Imaginary; s += i; sx += i * b.X[m]; }
            return sx / s;
        }

        /// <summary>d(phi)/d(theta) of total reflection (Born and Wolf 1.5.4), m = n2 / n1.</summary>
        private static double PhaseSlope(double theta, double m, bool s)
        {
            Func<double, double> phi = th => -2 * Math.Atan(Math.Sqrt(Math.Sin(th) * Math.Sin(th) - m * m) / ((s ? 1 : m * m) * Math.Cos(th)));
            const double h = 1e-6;
            return (phi(theta + h) - phi(theta - h)) / (2 * h);
        }

        [Test(Category = "coatings", Reference = "Artmann, Ann. Phys. 437, 87 (1948): a beam totally reflected inside glass (n = 1.5, 45 deg) is shifted by D = -(1/k) d(phi)/d(theta), phi the Fresnel phase (Born and Wolf 1.5.4), s and p. D holds for a narrow angular spectrum: a beam of 1/e^2 radius w is shifted by the average of D over its angular spectrum", Tolerance = "1e-3 relative: the average of D at w = 20 wavelengths, D itself at w = 80 wavelengths")]
        public void TotalReflection_ShiftsTheBeamByTheArtmannDistance()
        {
            const double n = 1.5; double th = Math.PI / 4, k = n * W0 / Cl;
            foreach (bool s in new[] { false, true })
                foreach (double w in new[] { 20 * Lam, 80 * Lam })
                {
                    var (outp, _, b, g) = Beam(Term(n, 1.0, th, "reflect"), w, w < 50 * Lam ? 512 : 1024, 5 * w, n, s, 32);
                    // p is along -x
                    double shift = -Centroid(Field(outp, g, 32, s), b);
                    double point = -PhaseSlope(th, 1 / n, s) / k;
                    double sum = 0, weight = 0;
                    for (int j = -2000; j <= 2000; j++)
                    {
                        double kt = j / 2000.0 * 10 / w, d = Math.Asin(kt / k), wt = Math.Exp(-kt * kt * w * w / 2);
                        sum += wt * (-PhaseSlope(th + d, 1 / n, s) / (k * Math.Cos(d))); weight += wt;
                    }
                    double average = sum / weight;
                    Console.WriteLine("  " + (s ? "s" : "p") + " w " + (w / Lam).ToString("G3") + " lambda: shift " + shift.ToString("G8") + " m, Artmann " + point.ToString("G8") + " m, angle average " + average.ToString("G8") + " m");
                    Assert.Close(average, shift, 1e-3, 0, "the shift is Artmann's averaged over the angular spectrum");
                    if (w > 50 * Lam) Assert.Close(point, shift, 1e-3, 0, "Artmann's shift for a wide beam");
                }
        }

        [Test(Category = "coatings", Reference = "Born and Wolf 1.5.2: a p-polarised beam through a Brewster face transmits each plane-wave component with the Fresnel amplitude at its own angle, |t_p|^2 = 1 - r_p^2 in power, r_p = tan(theta_i - theta_t) / tan(theta_i + theta_t)", Tolerance = "1e-10 relative per wavevector")]
        public void BrewsterFace_TransmitsEachWavevectorWithItsOwnFresnelAmplitude()
        {
            const double n = 1.5, w = 20 * Lam; double th = Math.Atan(n), k = W0 / Cl;
            var (outp, inp, b, g) = Beam(Term(1.0, n, th, "refract"), w, 256, 5 * w, 1.0, false, 32);
            var eo = Field(outp, g, 32, false); var ei = Field(inp, g, 32, false);
            b.ToK(eo, 1); b.ToK(ei, 1);
            double peak = ei.Max(v => v.Magnitude); int checkedModes = 0;
            for (int m = 0; m < b.M; m++)
            {
                if (ei[m].Magnitude < 1e-3 * peak) continue;
                double ti = th + Math.Asin(-b.Kx[m] / k), tt = Math.Asin(Math.Sin(ti) / n);
                double r = Math.Tan(ti - tt) / Math.Tan(ti + tt);
                Assert.Close(Math.Sqrt(1 - r * r), eo[m].Magnitude / ei[m].Magnitude, 1e-10, 0, "|t_p| at k_x = " + b.Kx[m].ToString("G4"));
                checkedModes++;
            }
            Assert.Greater(checkedModes, 10, "modes checked");
        }

        [Test(Category = "coatings", Reference = "Born and Wolf 1.5.2 and 1.5.4: each plane-wave component of a beam reflected inside glass (n = 1.5) has the Fresnel coefficient at its own angle, r_s = (n1 c - q) / (n1 c + q), r_p = (n2^2 c - n1 q) / (n2^2 c + n1 q), q = sqrt(n2^2 - n1^2 sin^2 theta) (positive imaginary beyond the critical angle); a beam of 1/e^2 radius 8 wavelengths at 43 deg straddles the critical angle 41.81 deg, where the coefficient has a square-root branch point", Tolerance = "1e-9 of the central coefficient per wavevector, s and p")]
        public void AcrossTheCriticalAngle_EveryWavevectorHasItsOwnFresnelCoefficient()
        {
            const double n = 1.5, w = 8 * Lam; double th = 43 * Math.PI / 180, k = n * W0 / Cl, critical = Math.Asin(1 / n);
            var t = Term(n, 1.0, th, "reflect");
            foreach (bool s in new[] { false, true })
            {
                var (outp, inp, b, g) = Beam(t, w, 512, 10 * w, n, s, 32);
                Complex Fresnel(double a)
                {
                    double c = Math.Cos(a), si = n * Math.Sin(a);
                    var q = Complex.Sqrt(new Complex(1 - si * si, 0));
                    return s ? (n * c - q) / (n * c + q) : (c - n * q) / (c + n * q);
                }
                var central = t.Coefficients(g.OmegaAbsolute[32]);
                Complex c0 = s ? central.Rs : central.Rp;
                var eo = Field(outp, g, 32, s); var ei = Field(inp, g, 32, s);
                b.ToK(eo, 1); b.ToK(ei, 1);
                double peak = ei.Max(v => v.Magnitude), worst = 0; int below = 0, above = 0;
                for (int m = 0; m < b.M; m++)
                {
                    if (ei[m].Magnitude < 1e-3 * peak) continue;
                    double a = th + Math.Asin(-b.Kx[m] / k);
                    if (a < critical) below++; else above++;
                    worst = Math.Max(worst, (eo[m] / ei[m] - c0 * Fresnel(a) / Fresnel(th)).Magnitude);
                }
                Console.WriteLine("  " + (s ? "s" : "p") + ": " + below + " wavevectors below the critical angle, " + above + " above, largest error " + worst.ToString("G3"));
                Assert.Greater(below, 3, "wavevectors below the critical angle"); Assert.Greater(above, 10, "above");
                Assert.Less(worst, 1e-9, "coefficient");
            }
        }

        [Test(Category = "coatings", Reference = "conservation: a beam reflected inside glass across the critical angle loses the part that is transmitted, booked as \"coating\", so input - output = sum of the losses", Tolerance = "1e-9 of the input energy")]
        public void AcrossTheCriticalAngle_TheEnergyBudgetCloses()
        {
            var sys = O("format", "ultrafast-system", "version", 2, "name", "total reflection");
            sys.Set("elements", A(
                O("id", "src", "type", "gap", "lengthM", 0.0, "material", "Vacuum",
                  "transverse", O("model", "cartesian", "nx", 256, "ny", 32, "initialProfile", O("kind", "gaussian", "radiusM", 8 * 1030e-9))),
                O("id", "m", "type", "mirror", "before", "FusedSilica", "after", "Vacuum", "aoiDeg", 45.0, "coating", O("kind", "none"))));
            var r = Go(Systems.SystemDescription.FromJson(sys), Spec(Gauss(1030e-9, 30e-15, 1e-6), O("physics", O("angleResolvedCoatings", true))));
            var rec = r.Records.First(x => x.Id == "m");
            double loss = rec.LossJ.Values.Sum();
            Console.WriteLine("  lost " + (loss / rec.EnergyInJ).ToString("G4") + " of the input");
            Assert.Greater(loss, 1e-4 * rec.EnergyInJ, "part of the beam is below the critical angle");
            Assert.Close(rec.EnergyInJ, rec.EnergyOutJ + loss, 1e-9, 0, "budget");
            Assert.True(r.Output.Profile.Exact, "the profile stays exact");
        }

        [Test(Category = "coatings", Reference = "Maxwell, div D = 0: in a homogeneous medium a p wave of the transfer-matrix solution, travelling into the substrate with wave vector k0 (xi, 0, N cos theta), is transverse: xi E_x + N cos theta E_z = 0", Tolerance = "1e-14 relative")]
        public void LongitudinalFieldOfAPWave_IsTransverseToItsWaveVector()
        {
            // a layer of the substrate's index on a matched substrate: the field in it is the forward wave alone
            var glass = FilmStack.Constant(1.5);
            var layers = new[] { new FilmLayer { Material = glass, ThicknessM = 0.3 * Lam } };
            double xi = 1.5 * Math.Sin(0.6);
            var sol = ThinFilmFields.Solve(glass, glass, layers, W0, xi, true);
            foreach (double y in new[] { 0.0, 0.1 * Lam, 0.3 * Lam })
            {
                var (b, c) = sol.Layers[0].At(y);
                var ez = ThinFilmFields.LongitudinalE(c, xi, sol.Layers[0].Nc);
                Assert.Less((xi * b + 1.5 * Math.Cos(0.6) * ez).Magnitude, 1e-14 * b.Magnitude, "k . E at " + y);
            }
        }

        private static ICoating Stack(params (double n, double d)[] layers)
            => new StackCoating(layers.Select(x => new FilmLayer { Material = FilmStack.Constant(x.n), ThicknessM = x.d }).ToList(), "stack");

        private static ICoating Gti()
        {
            const double h = 2.1, l = 1.45;
            var layers = new System.Collections.Generic.List<(double, double)>();
            layers.Add((h, Lam / 4 / h)); layers.Add((l, 3 * Lam / l));
            for (int i = 0; i < 16; i++) { layers.Add((h, Lam / 4 / h)); layers.Add((l, Lam / 4 / l)); }
            layers.Add((h, Lam / 4 / h));
            return Stack(layers.ToArray());
        }

        [Test(Category = "coatings", Reference = "Artmann's shift of a Gires-Tournois mirror at 10 deg, D(omega) = -(1/k) d(phi)/d(theta) with phi from the thin-film transfer matrix (finite difference in angle): its change with frequency is the spatial chirp of the reflected beam", Tolerance = "1e-3 relative")]
        public void GiresTournoisMirror_HasTheSpatialChirpOfTheArtmannShift()
        {
            double th = 10 * Math.PI / 180; const double w = 200e-6;
            var t = Term(1.0, 1.45, th, "reflect", Gti());
            var (outp, _, b, g) = Beam(t, w, 512, 5 * w, 1.0, false, 30, 34);
            double Artmann(int bin)
            {
                double om = g.OmegaAbsolute[bin]; const double h = 1e-6;
                var up = t.CoefficientsAt(om, th + h).Rp; var dn = t.CoefficientsAt(om, th - h).Rp;
                return -(up / dn).Phase / (2 * h) / (om / Cl);
            }
            double d1 = -Centroid(Field(outp, g, 30, false), b), d2 = -Centroid(Field(outp, g, 34, false), b);
            Console.WriteLine("  shift " + d1.ToString("G6") + " / " + d2.ToString("G6") + " m, Artmann " + Artmann(30).ToString("G6") + " / " + Artmann(34).ToString("G6") + " m");
            Assert.Greater(Math.Abs(Artmann(34) - Artmann(30)), 0.05 * Math.Abs(Artmann(30)), "the chirp is not negligible");
            Assert.Close(Artmann(34) - Artmann(30), d2 - d1, 1e-3, 0, "change of the shift with frequency");
        }

        [Test(Category = "coatings", Reference = "symmetry: at normal incidence the coefficients are even in the angle, so a 1 mm beam on a quarter-wave mirror is not changed to first order", Tolerance = "profile change below 1e-5 of its peak")]
        public void QuarterWaveMirror_AtNormalIncidence_LeavesAWideBeamUnchanged()
        {
            const double h = 2.1, l = 1.45;
            var layers = Enumerable.Range(0, 25).Select(i => i % 2 == 0 ? (h, Lam / 4 / h) : (l, Lam / 4 / l)).ToArray();
            var t = Term(1.0, 1.45, 0, "reflect", Stack(layers));
            var grid = FrequencyGrid.Create(64, 4e-15, W0);
            var b = new CartesianBasis(64, 64, 5e-3, 5e-3);
            var prof = TransverseOps.FromShape(b, null, 1e-3, 1e-3, double.PositiveInfinity, _ => 1.0, new[] { grid.OmegaAbsolute[28], grid.OmegaAbsolute[36] }, "src");
            var ax = new Complex[grid.N]; var ay = new Complex[grid.N];
            foreach (int i in new[] { 28, 36 }) ax[i] = t.Coefficients(grid.OmegaAbsolute[i]).Rp;
            var p = new PulseField(grid, ax, ay) { Profile = prof };
            var q = AngularCoating.Apply(p, t, false, out _, out _);
            double peak = prof.Data.Max(v => v.Magnitude), worst = 0;
            for (int j = 0; j < prof.Data.Length; j++) worst = Math.Max(worst, (q.Profile.Data[j] - prof.Data[j]).Magnitude / peak);
            Console.WriteLine("  largest profile change " + worst.ToString("G3"));
            Assert.Less(worst, 1e-5, "profile change");
        }

        private static JsonObject MirrorSystem(string transverse, double aoiDeg)
        {
            var layers = new JsonArray(Enumerable.Range(0, 21).Select(i => (JsonValue)(i % 2 == 0 ? O("n", 2.1, "qwot", 1.0) : O("n", 1.45, "qwot", 1.0))).ToArray());
            // designed away from the pulse: at 45 deg the pulse sits on the band edge, where r depends strongly on the angle
            var coat = O("kind", "stack", "designWavelengthM", 1180e-9, "layers", layers);
            var src = O("id", "src", "type", "gap", "lengthM", 0.0, "material", "Vacuum");
            if (transverse != null) src.Set("transverse", O("model", transverse, "nx", 64, "ny", 64, "points", 64, "initialProfile", O("kind", "gaussian", "radiusM", 20e-6)));
            var sys = O("format", "ultrafast-system", "version", 2, "name", "angle-resolved mirror");
            sys.Set("elements", A(src, O("id", "m", "type", "mirror", "before", "Vacuum", "after", "FusedSilica", "aoiDeg", aoiDeg, "coating", coat)));
            return sys;
        }

        private static RunResult Run(string transverse, double aoiDeg, bool on)
            => Go(Systems.SystemDescription.FromJson(MirrorSystem(transverse, aoiDeg)),
                Spec(Gauss(1030e-9, 30e-15, 1e-6), O("physics", O("angleResolvedCoatings", on))));

        [Test(Category = "coatings", Reference = "definition: without a carried profile the run is the same with physics.angleResolvedCoatings on and off", Tolerance = "bit for bit")]
        public void WithoutAProfile_TheRunIsUnchanged()
        {
            var a = Run(null, 45, true); var b = Run(null, 45, false);
            for (int i = 0; i < a.Output.Grid.N; i++)
                Assert.True(a.Output.Ax[i] == b.Output.Ax[i] && a.Output.Ay[i] == b.Output.Ay[i], "bin " + i);
        }


        // a spatial bulk element of (almost) no length whose front face carries a coating: its entry factor is applied on the (k, omega) field
        private static RunResult Face(bool element, bool nonlinear, double aoiDeg, bool on)
        {
            var coat = O("kind", "stack", "designWavelengthM", 1400e-9, "layers", A(O("n", 2.1, "qwot", 1.0)));
            var tv = O("model", "cartesian", "nx", 64, "ny", 64, "spectralSamples", 32, "initialProfile", O("kind", "gaussian", "radiusM", 20e-6));
            var sys = O("format", "ultrafast-system", "version", 2, "name", "coated face of a spatial element");
            if (element)
                sys.Set("elements", A(O("id", "w", "type", "plate", "material", "FusedSilica", "medium", "Vacuum", "thicknessM", 1e-18, "aoiDeg", aoiDeg,
                    "coatingFront", coat, "faces", O("back", O("fresnel", false)), "nonlinear", nonlinear, "transverse", tv)));
            else
                sys.Set("elements", A(O("id", "src", "type", "gap", "lengthM", 0.0, "material", "Vacuum", "transverse", tv),
                    O("id", "w", "type", "interface", "before", "Vacuum", "after", "FusedSilica", "aoiDeg", aoiDeg, "coating", coat)));
            return Go(Systems.SystemDescription.FromJson(sys), Spec(Gauss(1030e-9, 500e-15, 1e-12), O("physics", O("angleResolvedCoatings", on))));
        }

        [Test(Category = "coatings", Reference = "consistency: a spatial bulk element of no length with a coated front face at 45 deg gives the field of the carried-profile path (an interface after a profile source), in the linear and in the nonlinear (k, omega) solver, depolarised light included", Tolerance = "1e-8 of the peak at the stored frequencies")]
        public void CoatedFaceOfASpatialElement_EqualsTheCarriedProfilePath()
        {
            var reference = Face(false, false, 45, true).Output;
            foreach (bool nonlinear in new[] { false, true })
            {
                var q = Face(true, nonlinear, 45, true).Output;
                var g = q.Grid;
                // the physical field (1-D spectrum times profile) at the frequencies the carried-profile path stores, where it is exact; between them it
                // interpolates the factor, and the split of a phase between the 1-D spectrum and the profile is a convention
                var stored = reference.Profile.Omega;
                Assert.True(stored.SequenceEqual(q.Profile.Omega), "the same stored frequencies");
                double worst = 0, peak = 0, top = 0;
                var theirs = reference.Profile.At(stored, false);
                foreach (bool y in new[] { false, true })
                {
                    var a = q.Profile.At(stored, y); var b = reference.Profile.At(stored, y);
                    for (int f = 0; f < stored.Length; f++)
                    {
                        int i = Enumerable.Range(0, g.N).First(j => g.OmegaAbsolute[j] == stored[f]);
                        Complex sa = y ? q.Ay[i] : q.Ax[i], sb = y ? reference.Ay[i] : reference.Ax[i];
                        for (int m = 0; m < a.Length / stored.Length; m++)
                        {
                            int k = m * stored.Length + f;
                            worst = Math.Max(worst, (a[k] * sa - b[k] * sb).Magnitude); peak = Math.Max(peak, (b[k] * sb).Magnitude);
                        }
                    }
                }
                worst /= peak;
                double w = stored[stored.Length / 2];
                theirs = reference.Profile.At(new[] { w }, false);
                top = theirs.Max(v => v.Magnitude);
                var plain = Face(true, nonlinear, 45, false).Output.Profile.At(new[] { w }, false);
                double effect = 0;
                for (int m = 0; m < theirs.Length; m++) effect = Math.Max(effect, (plain[m] - theirs[m]).Magnitude / top);
                Console.WriteLine("  nonlinear " + nonlinear + ": field " + worst.ToString("G3") + " (angle effect " + effect.ToString("G3") + ")");
                Assert.Greater(effect, 1e-4, "the angle dependence is not negligible here");
                Assert.Less(worst, 1e-8, "field");
                Assert.True(q.Profile.DataY != null == (reference.Profile.DataY != null), "depolarisation");
            }
        }

        [Test(Category = "coatings", Reference = "definition: at normal incidence the element leaves the entry face to the 1-D coefficients, so on and off give the same run", Tolerance = "bit for bit")]
        public void CoatedFaceOfASpatialElement_AtNormalIncidence_IsUnchanged()
        {
            foreach (bool nonlinear in new[] { false, true })
            {
                var a = Face(true, nonlinear, 0, true).Output; var b = Face(true, nonlinear, 0, false).Output;
                for (int i = 0; i < a.Grid.N; i++) Assert.True(a.Ax[i] == b.Ax[i] && a.Ay[i] == b.Ay[i], "bin " + i);
                for (int j = 0; j < a.Profile.Data.Length; j++) Assert.True(a.Profile.Data[j] == b.Profile.Data[j], "profile " + j);
            }
        }

        [Test(Category = "coatings", Reference = "conservation: the energy the angle dependence adds or removes is booked as \"coating\", so input - output = sum of the losses", Tolerance = "1e-9 of the input energy")]
        public void OnACarriedProfile_TheEnergyBudgetCloses()
        {
            var on = Run("cartesian", 45, true); var off = Run("cartesian", 45, false);
            var rec = on.Records.First(r => r.Id == "m");
            Assert.Close(rec.EnergyInJ, rec.EnergyOutJ + rec.LossJ.Values.Sum(), 1e-9, 0, "budget");
            double d = off.Output.TotalEnergyJ() - on.Output.TotalEnergyJ();
            Console.WriteLine("  energy with / without the angle dependence: " + on.Output.TotalEnergyJ().ToString("G10") + " / " + off.Output.TotalEnergyJ().ToString("G10") + " J");
            Assert.Greater(Math.Abs(d), 1e-6 * rec.EnergyInJ, "a focused beam on a band edge reflects differently");
            Assert.True(on.Output.Profile.Exact, "the profile stays exact");
        }

        [Test(Category = "coatings", Reference = "a radial grid holds |k| only: at oblique incidence the factor is not applied and the run warns", Tolerance = "same output as with the option off")]
        public void RadialGridAtObliqueIncidence_Warns()
        {
            var on = Run("radial", 45, true); var off = Run("radial", 45, false);
            Assert.True(on.Warnings.Any(w => w.Contains("angle-resolved coating factor is not applied")), "warning");
            Assert.Close(off.Output.TotalEnergyJ(), on.Output.TotalEnergyJ(), 1e-12, 0, "unchanged");
        }
    }
}
