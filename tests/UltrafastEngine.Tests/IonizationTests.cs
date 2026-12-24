using System;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Stage 1.5: ionisation rates (PPT, ADK, Keldysh) and the plasma response.</summary>
    [TestArea("Photo-ionisation and plasma")]
    public class IonizationTests
    {
        [Test(Reference = "tabulated Dawson and elliptic-integral values", Tolerance = "1e-12, 1e-07, 1e-06")]
        public void SpecialFunctions_DawsonAndElliptic()
        {
            Assert.Close(0.5380795069127684, IonizationMath.Dawson(1.0), 1e-7, 0, "D(1)");
            Assert.Close(0.0993359924, IonizationMath.Dawson(0.1), 1e-7, 0, "D(0.1)");
            Assert.Close(0.1021340744, IonizationMath.Dawson(5.0), 1e-6, 0, "D(5)");
            var (k, e) = IonizationMath.Elliptic(0.5);
            Assert.Close(1.8540746773013719, k, 1e-12, 0, "K(m = 0.5)");
            Assert.Close(1.3506438810476755, e, 1e-12, 0, "E(m = 0.5)");
        }

        private static double Slope(IIonizationRate r, double i) => Math.Log(r.Rate(1.1 * i) / r.Rate(i)) / Math.Log(1.1);

        [Test(Reference = "PPT rate: multiphoton I^K and tunnelling (ADK) limits", Tolerance = "3 %, 15 %")]
        public void Ppt_MultiphotonAndTunnelLimits()
        {
            double w800 = W(800e-9);
            var ar = new PptRate(15.760, w800, 1, 1);
            // multiphoton: W ~ I^K, K = 11 photons of 1.55 eV for argon
            Assert.Close(11, Slope(ar, 1e13), 0.03, 0, "multiphoton order at 1e9 W/cm^2 (gamma ~ 100)");
            Assert.Less(Slope(ar, 1e17), Slope(ar, 1e13), "the effective order falls towards the tunnel regime");
            // tunnel limit (gamma << 1, long wavelength): PPT -> cycle-averaged ADK
            double wLong = W(10e-6);
            var pLong = new PptRate(15.760, wLong, 1, 1); var adk = new AdkRate(15.760, 1, 1);
            Assert.Close(1.0, pLong.Rate(1e18) / adk.Rate(1e18), 0.15, 0, "PPT/ADK at gamma ~ 0.1");
            // order of magnitude at 1e14 W/cm^2, 800 nm
            double w = ar.Rate(1e18);
            Assert.True(w > 1e9 && w < 1e13, "argon rate at 1e14 W/cm^2: " + w.ToString("G3") + " /s");
        }

        [Test(Reference = "Keldysh: K = ceil(U_g / ħω)", Tolerance = "8 %")]
        public void Keldysh_MultiphotonOrderForFusedSilica()
        {
            var k = new KeldyshRate(9.0, 0.635, W(800e-9), 2.1e28, 1.45);
            Assert.Close(6, Slope(k, 1e15), 0.08, 0, "6-photon absorption across a 9 eV gap at 800 nm");
            Assert.Greater(k.Rate(1e17), k.Rate(1e16) * 1e3, "steep");
        }

        [Test(Reference = "Rolle, Bergé, Duchateau & Skupin, \"Filamentation of ultrashort laser pulses in silica glass and KDP crystal: a comparative study\", arXiv:1405.4171 (2014), section II.B and Fig. 1(b): the standard Keldysh rate of fused silica " +
            "(Ug = 9 eV, rho_nt = 2.1e22 cm^-3, n0 = 1.454, 800 nm) is 'in average about 70 times larger' than sigma_5 I^5 with sigma_5 = 1.0e-59 s^-1 cm^10 W^-5 for 10 <= I <= 200 TW/cm^2 " +
            "(fetched 2026-12-02); the reduced mass is not printed there: m* = 0.635 m_e of their ref. [13] (Couairon et al., Phys. Rev. B 71, 125435 (2005)) is assumed; both sides are rates per neutral (s^-1), as in their Eqs. (4) and (6g). Sensitivity (physics review): " +
            "the ratio is 125 at m* = 0.5 and 15 at m* = 1.0; the average is taken as the mean of ln(ratio) over lg I (36 median, 51 linear in I, 84 arithmetic in lg I), while the ratio itself runs from 11 to 191 over the range", Tolerance = "30 % on the log-averaged ratio (the published 'about 70' is an average read over a log plot; 64.7 found)")]
        public void Keldysh_FusedSilica_AgainstThePublishedRatioToTheKdpRate()
        {
            // WP MB4: the device evaluates this formula in closed form (uf_ion_rate); here the host formula against the published comparison
            var k = new KeldyshRate(9.0, 0.635, W(800e-9), 2.1e28, 1.454);
            double sum = 0; int count = 0;
            for (double lg = 13; lg <= Math.Log10(200e12) + 1e-9; lg += 0.01, count++)
            {
                double iCm2 = Math.Pow(10, lg), mpi = 1.0e-59 * Math.Pow(iCm2, 5);   // s^-1 (per neutral, as W(I) in rho_nt W(I))
                sum += Math.Log(k.Rate(iCm2 * 1e4) / mpi);
            }
            double ratio = Math.Exp(sum / count);
            Console.WriteLine("    Keldysh (fused silica) / sigma_5 I^5, log-averaged over 10-200 TW/cm^2: " + ratio.ToString("G3") + " (published: about 70)");
            Assert.Close(70, ratio, 0.3, 0, "log-averaged ratio Keldysh / sigma_5 I^5");
        }

        [Test(Reference = "ρ = ∫ W dt; Drude blue shift", Tolerance = "3 %")]
        public void Plasma_ElectronDensityBlueshiftAndAbsorption()
        {
            double lam = 800e-9, E = 1e-3, area = 1e-7, tau = 50e-15;
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "argon", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", area), "ionization", O("avalanche", false))));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", tau, "energyJ", E));
            var r = Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
            var rec = r.Records[0];
            // expected density: rho_n int W(I(t)) dt on the input pulse (low ionisation fraction)
            var ppt = new PptRate(15.760, W(lam), 1, 1);
            var pw = PulseMetrics.TemporalPower(r.Input); double dt = r.Input.Grid.DTime, s = 0;
            foreach (var p in pw) s += ppt.Rate(p / area) * dt;
            double rhoN = 1e5 / (1.380649e-23 * 293.15);
            Assert.Close(rhoN * s, rec.Values["peakElectronDensityM3"], 0.03, 0, "electron density = rho_n int W dt");
            Assert.Greater(SpectralCentroid(r.Output), SpectralCentroid(r.Input), "plasma blue-shifts the pulse");
            Assert.True(rec.LossJ.ContainsKey("absorption") && rec.LossJ["absorption"] > 0, "ionisation takes energy from the pulse");
        }
        private static Results.RunResult AirGap(double energyJ, bool skip, double lengthM = 0.5)
        {
            // an air gap of a multipass cell: 1030 nm, 300 fs, constant area 1 mm^2, rotational Raman of air, PPT ionisation of N2 and O2
            var o = O("format", "ultrafast-system", "version", 2, "name", "gap");
            o.Set("elements", A(O("id", "air", "type", "bulk", "material", "Air", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", 1e-6), "ionization", O("skipNegligible", skip))));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 300e-15, "energyJ", energyJ));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        [Test(Reference = "bound: rates at 4 x the entry peak intensity over 4 x E / P_pk keep the Drude phase below 1e-6 rad and the absorbed fraction below 1e-9", Tolerance = "the skipped and full runs differ by less than 1e-6 (relative L2 of the field)")]
        public void NegligibleIonisation_IsSkipped_AndTheResultDoesNotChange()
        {
            // 100 uJ in 1 mm^2: 3e14 W/m^2 (3e10 W/cm^2), four orders of magnitude below the ionisation of air
            var skipped = AirGap(100e-6, true);
            var full = AirGap(100e-6, false);
            Assert.True(skipped.Records[0].Notes.Any(n => n.StartsWith("ionization skipped as negligible")), "note on the skipped element");
            Assert.True(!full.Records[0].Notes.Any(n => n.StartsWith("ionization skipped")), "skipNegligible false keeps it");
            double num = 0, den = 0;
            for (int i = 0; i < full.Output.Grid.N; i++) { var d = skipped.Output.Ax[i] - full.Output.Ax[i]; num += d.Real * d.Real + d.Imaginary * d.Imaginary; den += full.Output.Ax[i].Real * full.Output.Ax[i].Real + full.Output.Ax[i].Imaginary * full.Output.Ax[i].Imaginary; }
            Assert.Less(Math.Sqrt(num / den), 1e-6, "skipped vs full output field");
            Assert.Less(full.Records[0].Values["peakElectronDensityM3"], skipped.Records[0].Values["ionizationDensityBoundM3"], "the bound is above the density the full run found");
        }

        [Test(Reference = "the exact rate models (ADK, Keldysh, MPI) against their ln W / ln I table (PlasmaDeviceSpec.RateFromTable, the arithmetic of the single-precision device kernels): the ionised density int W(I(t)) dt of Gaussian pulses; PPT is not read from the table", Tolerance = "1e-12 for MPI (a straight line in the table); 1e-5 for ADK and Keldysh")]
        public void PlasmaDeviceTable_ReproducesTheIonisedDensity()
        {
            double w0 = W(800e-9);
            var rates = new (string name, IIonizationRate r)[]
            {
                ("ADK argon", new AdkRate(15.760)),
                ("Keldysh fused silica", new KeldyshRate(9.0, 0.635, w0, 2.2e28, 1.45)),
                ("MPI K = 6", new MpiRate(1e-80, 6, 9.0)),
            };
            foreach (var (name, r) in rates)
            {
                var pr = new PlasmaResponse(); pr.Channels.Add(new PlasmaResponse.Channel { Name = name, Rate = r, DensityM3 = 1e25 });
                var spec = pr.DeviceForm(w0, new[] { w0 });
                double worstLocal = 0, worst = 0;
                for (double lg = 13; lg <= 19; lg += 0.0137)
                {
                    double I = Math.Pow(10, lg), exact = r.Rate(I);
                    if (exact > 1e-20 * r.Rate(1e18)) worstLocal = Math.Max(worstLocal, Math.Abs(spec.RateFromTable(0, I) / exact - 1));
                }
                foreach (double peak in new[] { 1e16, 3e16, 1e17, 3e17, 1e18 })
                {
                    double se = 0, st = 0;
                    for (int i = -4000; i <= 4000; i++) { double I = peak * Math.Exp(-4 * Math.Log(2) * Math.Pow(i * 0.25e-15 / 50e-15, 2)); se += r.Rate(I); st += spec.RateFromTable(0, I); }
                    if (se > 0) worst = Math.Max(worst, Math.Abs(st / se - 1));
                }
                Console.WriteLine("    " + name + ": worst local rate error " + worstLocal.ToString("E2") + ", worst density error " + worst.ToString("E2"));
                Assert.Greater(worst, 0, name + ": the densities were compared");
                Assert.Less(worst, name.StartsWith("MPI") ? 1e-12 : 1e-5, name + ": ionised density from the table");
            }
            // PPT has a square-root kink at every channel closing, which the table misses (7e-4 in the ionised density of a pulse): the device
            // evaluates it in closed form in double and refuses it in single precision
            var ppt = new PlasmaResponse(); ppt.Channels.Add(new PlasmaResponse.Channel { Name = "Ar", Rate = new PptRate(15.760, w0, 1, 1), DensityM3 = 1e25 });
            Assert.Equal(PlasmaDeviceSpec.RateKindPpt, ppt.DeviceForm(w0, new[] { w0 }).RateParameters[0], "PPT in closed form on the device");
        }

        [Test(Reference = "limit: the PPT rate vanishes with the field; an intensity small enough that the Keldysh parameter overflows (the far wing of a pulse) has rate 0, not NaN")]
        public void Ppt_VanishingIntensity_HasZeroRate()
        {
            var ppt = new PptRate(15.760, W(800e-9), 1, 1);
            foreach (double i in new[] { 0.0, 1e-320, 1e-300, 1e-200, 1e-30 }) Assert.Equal(0.0, ppt.Rate(i), "I = " + i);
        }

        [Test]
        public void Plate_ElementLevelIonization_IsApplied_AsOnABulkElement()
        {
            // the plate's ionization key was accepted by the schema but not passed to its inside (BulkPassKeys) before 2026-11-17
            JsonObject El(string type) => type == "plate"
                ? O("id", "w", "type", "plate", "material", "FusedSilica", "thicknessM", 1e-3, "coating", O("kind", "ideal", "R", 0.0), "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", O("skipNegligible", false))
                : O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", O("skipNegligible", false));
            var run = Spec(O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 50e-15, "energyJ", 3e-4), O("physics", O("selfSteepening", false)));
            var plate = Go(Sys(El("plate")), run).Records[0];
            var bulk = Go(Sys(El("bulk")), run).Records[0];
            Assert.True(plate.Values.ContainsKey("peakElectronDensityM3"), "the plate ionises: " + string.Join(" | ", plate.Notes));
            Assert.Close(bulk.Values["peakElectronDensityM3"], plate.Values["peakElectronDensityM3"], 1e-9, 0, "plate = bulk of the same glass and length");
        }

        [Test]
        public void StrongIonisation_IsNotSkipped()
        {
            // 100 mJ in 1 mm^2 at 300 fs: 3e17 W/m^2 (3e13 W/cm^2), air ionises
            var r = AirGap(100e-3, true, 0.01);
            Assert.True(!r.Records[0].Notes.Any(n => n.StartsWith("ionization skipped")), "kept");
            Assert.Greater(r.Records[0].Values["peakElectronDensityM3"], 0, "plasma formed");
        }

        [Test(Reference = "Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6 and 15: the avalanche is fed by inverse-bremsstrahlung absorption, which the Drude imaginary part already is", Tolerance = "1e-4")]
        public void Plasma_Avalanche_DoesNotAbsorbTheFieldASecondTime()
        {
            // A weak pulse (about 5e11 W/m2) in a prepared plasma that absorbs 33 % of the amplitude: the avalanche cannot change the density
            // over the pulse, so the output energy must be the same with it on or off. Counting the energy twice would double the absorption.
            var off = PreparedPlasma(1e24, 0.01, 10e-15, false, avalanche: false);
            var on = PreparedPlasma(1e24, 0.01, 10e-15, false, avalanche: true);
            double eOff = off.Output.TotalEnergyJ(), eOn = on.Output.TotalEnergyJ();
            Assert.Less(eOff / off.Input.TotalEnergyJ(), 0.9, "the plasma absorbs (the test can tell a double count)");
            Assert.Close(eOff, eOn, 1e-4, 0, "output energy with and without the avalanche");
        }

        // ----------------------------------------------------------------------------------------------- Drude dispersion

        private const double E0 = 1.602176634e-19, Me = 9.1093837015e-31, Eps0 = 8.8541878128e-12, Cc = 2.99792458e8;

        /// <summary>A prepared plasma of fixed density in a dispersionless n = 1.45 solid: no ionisation (sigmaK = 0), no Kerr.</summary>
        private static RunResult PreparedPlasma(double rho, double lenM, double fwhmS, bool carrierResolved, bool freqResolved = true, double tauC = 20e-15, double lam = 800e-9, bool avalanche = false)
        {
            var mat = FlatMaterial(0.0, 1.45);
            var ion = O("model", "mpi", "sigmaK", 0.0, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "electronDensityM3", rho, "collisionTimeS", tauC, "recombinationTimeS", 1e30, "avalanche", avalanche, "frequencyResolved", freqResolved);
            var sys = Sys(O("id", "cell", "type", "bulk", "material", "m", "lengthM", lenM, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion));
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", mat));
            o.Set("elements", sys.ToJson()["elements"]);
            var extra = carrierResolved ? O("physics", O("selfSteepening", false, "fieldMode", "carrier")) : O("physics", O("selfSteepening", false));
            extra.Set("stepper", O("tolerance", 1e-11));
            return Go(SystemDescription.FromJson(o), Spec(Gauss(lam, fwhmS, 1e-9), extra));
        }

        private static RunResult IonisingGas(bool carrier, bool freqResolved, double lenM)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "argon", "lengthM", lenM, "beam", O("kind", "constant", "areaM2", 1e-7),
                "ionization", O("model", "mpi", "photons", 4, "sigmaK", 1e11 / Math.Pow(1e18, 4), "avalanche", false, "frequencyResolved", freqResolved, "recombinationTimeS", 1e30))));
            var run = O("format", "ultrafast-run", "version", 2, "physics", carrier ? O("selfSteepening", false, "fieldMode", "carrier") : O("selfSteepening", false));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 10e-15, "energyJ", 1.1e-3));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        [Test(Reference = "drift energy of electrons born at rest in a linearly polarised field: U_p = e² E0² / (4 m ω²) per electron (Corkum, Phys. Rev. Lett. 71, 1994 (1993))", Tolerance = "2 %")]
        public void Plasma_FrequencyResolved_TakesTheDriftEnergyOfTheElectronsBornInTheField()
        {
            // The electron current obeys dJ/dt = (e²/m) ρ(t) E, so electrons born in the pulse carry kinetic energy; after a long pulse the
            // part that stays is the drift energy, U_p of the field at birth (cycle-averaged over the birth phase). The carrier-frequency form
            // Δn(t) E(t) is a pure phase modulation and misses it. A 150 fs, 800 nm pulse (75 cycles) in argon with a 4-photon rate, in a 20 µm cell
            // (weak plasma: the first-order result holds to 0.1 %): the extra energy loss of the frequency-resolved run over the carrier-value run is
            // ∫ ρ̇(t) U_p(t) dt x area x length. The exact first-order energy change of the input pulse under the operator agrees with U_p to 0.3 %.
            double L = 2e-5, area = 1e-7, lam = 800e-9, w0 = 2 * Math.PI * Cc / lam, sig = 1e11 / Math.Pow(1e18, 4), N = 1e5 / (1.380649e-23 * 293.15);
            RunResult Run(bool fr)
            {
                var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
                o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "argon", "lengthM", L, "beam", O("kind", "constant", "areaM2", area),
                    "ionization", O("model", "mpi", "photons", 4, "sigmaK", sig, "avalanche", false, "frequencyResolved", fr, "recombinationTimeS", 1e30, "collisionTimeS", 1e-3))));
                var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-10));
                run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 150e-15, "energyJ", 1.596e-2));
                return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
            }
            var a = Run(true); var b = Run(false);
            double extra = b.Output.TotalEnergyJ() - a.Output.TotalEnergyJ(), heat = 0, dt = a.Input.Grid.DTime;
            foreach (var p in PulseMetrics.TemporalPower(a.Input))
            {
                double I = p / area, rate = sig * I * I * I * I * N, up = E0 * E0 * I / (2 * Me * Eps0 * Cc * w0 * w0);
                heat += rate * up * dt;
            }
            heat *= area * L;
            Assert.Greater(heat, 1e-7, "a measurable heating energy");
            Assert.Close(heat, extra, 0.02, 0, "extra absorbed energy = integral of (birth rate x U_p)");
            // the carrier-value run takes only the ionisation energy
            double ionisation = 0; foreach (var p in PulseMetrics.TemporalPower(a.Input)) ionisation += sig * Math.Pow(p / area, 4) * N * 15.76 * E0 * dt;
            Assert.Close(ionisation * area * L, b.Input.TotalEnergyJ() - b.Output.TotalEnergyJ(), 0.03, 0, "ionisation energy U_i per electron, both runs");
        }

        private static System.Numerics.Complex DrudeFactor(double rho, double n0, double w, double nu, double lenM) =>
            System.Numerics.Complex.Exp(System.Numerics.Complex.ImaginaryOne * (w / Cc) * (-rho * E0 * E0 / (2 * n0 * Eps0 * Me) / (w * new System.Numerics.Complex(w, nu))) * lenM);

        [Test(Reference = "Drude response of free electrons: Δn(ω) = -ω_p² / (2 n0 ω (ω + iν)) (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007))", Tolerance = "1e-8 (solver tolerance 1e-11), both field models")]
        public void Plasma_FixedDensity_FollowsTheFrequencyResolvedDrudeIndex_InEnvelopeAndCarrierMode()
        {
            // A prepared plasma of 1e24 /m^3 (no ionisation, no recombination) acts as a linear filter exp(i (ω/c) Δn(ω) L) on a 10 fs, 800 nm
            // pulse: 15.5 rad of phase and 33 % amplitude absorption at the carrier, with the 1/ω² dependence across the 0.13 ω0 bandwidth. The ratio of the
            // output spectra with and without the plasma must be that filter. Before the frequency-resolved operator the envelope used the carrier value
            // and carrier-resolved mode weighted it by ω / ω0²; frequencyResolved: false (below) is the carrier value and differs by far more than the tolerance.
            double rho = 1e24, L = 0.01, nu = 1 / 20e-15, n0 = 1.45;
            foreach (bool carrier in new[] { false, true })
            {
                var with = PreparedPlasma(rho, L, 10e-15, carrier); var without = PreparedPlasma(0, L, 10e-15, carrier);
                var w = with.Output.Grid.OmegaAbsolute; double amax = without.Output.Ax.Max(z => z.Magnitude), worst = 0, worstOld = 0; int used = 0;
                var old = PreparedPlasma(rho, L, 10e-15, carrier, false);
                for (int j = 0; j < w.Length; j++)
                {
                    if (without.Output.Ax[j].Magnitude < 0.01 * amax || w[j] <= 0) continue;
                    var f = DrudeFactor(rho, n0, w[j], nu, L);
                    worst = Math.Max(worst, (with.Output.Ax[j] / without.Output.Ax[j] - f).Magnitude);
                    worstOld = Math.Max(worstOld, (old.Output.Ax[j] / without.Output.Ax[j] - f).Magnitude);
                    used++;
                }
                Assert.Greater(used, 30, "bins above 1 % of the peak");
                Assert.Less(worst, 1e-8, (carrier ? "carrier-resolved" : "envelope") + ": output / input spectrum against the Drude filter");
                Assert.Greater(worstOld, 0.1, "frequencyResolved: false is the carrier-frequency value, which this test can tell apart");
            }
        }

        /// <summary>A prepared plasma with the carrier-value operator (frequencyResolved: false) on grids whose lattice centre is snapped away from the
        /// pulse carrier. Output / input (with / without the plasma) is exp(i k0 L Δn) at every bin, so Δn is read back exactly.</summary>
        [Test(Reference = "Drude index at the pulse carrier: Δn = -N_e / (2 n0 N_c (1 + 1/(ω0 τ)²)), Im Δn = -Re Δn / (ω0 τ), N_c = ε0 m_e ω0² / e² at the requested carrier ω0 (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6 and 15)",
            Tolerance = "1e-9 relative on Re and Im Δn (solver tolerance 1e-12); the grids with different lattice offsets agree to 1e-9")]
        public void Plasma_CarrierValue_UsesThePulseCarrier_NotTheLatticeCentre()
        {
            // Regression note (2026-12-14), measured before the fix: the response context passed omega0 = grid.OmegaCenter (the snapped lattice centre)
            // to the plasma while the solver used k0 at grid.ReportOmega (the pulse carrier). Lattice centre / carrier - 1 = -3.64e-3 (n 1024, 200 fs) and
            // +8.37e-4 (n 2048, 230 fs): Re dn was off this value by +7.32e-3 and -1.67e-3, Im dn by +1.10e-2 and -2.51e-3 (N_c ~ w^2 and the collision
            // factor taken at the lattice centre), so the two snapped grids disagreed by 9.0e-3 in Re dn; the unsnapped grid agreed to 6.5e-13.
            double rho = 5e23, L = 1e-3, tauC = 20e-15, n0 = 1.45, lam = 1030e-9, w0 = 2 * Math.PI * Cc / lam;
            RunResult Run(double d, bool snap, int n, double win)
            {
                var ion = O("model", "mpi", "sigmaK", 0.0, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "electronDensityM3", d, "collisionTimeS", tauC,
                    "recombinationTimeS", 1e30, "avalanche", false, "frequencyResolved", false, "skipNegligible", false);
                var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, n0)));
                o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion)));
                return Go(SystemDescription.FromJson(o), Spec(Gauss(lam, 30e-15, 1e-9), O("physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-12),
                    "grid", O("auto", false, "n", n, "windowS", win, "snapCarrier", snap))));
            }
            double rhoC = Eps0 * Me * w0 * w0 / (E0 * E0), wt = w0 * tauC, k0 = w0 / Cc;
            double dRe = -rho / (2 * n0 * rhoC) / (1 + 1 / (wt * wt)), dIm = -dRe / wt;
            var got = new System.Collections.Generic.List<(double re, double im)>();
            foreach (var (snap, n, win) in new[] { (true, 1024, 200e-15), (true, 2048, 230e-15), (false, 1024, 200e-15) })
            {
                var with = Run(rho, snap, n, win); var without = Run(0, snap, n, win);
                var g = with.Output.Grid;
                double off = Math.Abs(g.OmegaCenter / g.ReportOmega - 1);
                Console.WriteLine("    snap " + snap + ", n " + n + ", window " + (win * 1e15).ToString("F0") + " fs: lattice centre / carrier - 1 = " + (g.OmegaCenter / g.ReportOmega - 1).ToString("E3"));
                Assert.Close(w0, g.ReportOmega, 1e-12, 0, "the reported carrier is the requested one");
                if (snap) Assert.Greater(off, 5e-4, "the lattice centre is snapped well away from the carrier");
                int j = Enumerable.Range(0, g.N).OrderByDescending(i => without.Output.Ax[i].Magnitude).First();
                var z = System.Numerics.Complex.Log(with.Output.Ax[j] / without.Output.Ax[j]);
                double re = z.Imaginary / (k0 * L), im = -z.Real / (k0 * L);
                Console.WriteLine("    Re dn " + re.ToString("R") + " (" + (re / dRe - 1).ToString("E2") + "), Im dn " + im.ToString("R") + " (" + (im / dIm - 1).ToString("E2") + ")");
                Assert.Close(dRe, re, 1e-9, 0, "Re dn = -N_e / (2 n0 N_c (1 + 1/(w tau)^2)) with N_c at the carrier");
                Assert.Close(dIm, im, 1e-9, 0, "Im dn = -Re dn / (w tau) at the carrier");
                got.Add((re, im));
            }
            Assert.Greater(Math.Abs(got[0].re), 0, "measurable");
            for (int i = 1; i < got.Count; i++) { Assert.Close(got[0].re, got[i].re, 1e-9, 0, "Re dn independent of the lattice offset"); Assert.Close(got[0].im, got[i].im, 1e-9, 0, "Im dn independent of the lattice offset"); }
        }

        [Test(Reference = "the same Drude filter in the radial spatial model (a uniform plasma commutes with diffraction): energy transmission", Tolerance = "1e-7")]
        public void Plasma_FixedDensity_SpatialModel_AppliesTheSameDrudeFilter()
        {
            // The plasma is uniform, so it commutes with the diffraction of a wide beam: the energy with and without it differ by the
            // spectrum-weighted |filter|² of the input pulse, exactly as in the 1-D model.
            double rho = 1e24, L = 0.01, nu = 1 / 20e-15, n0 = 1.45;
            RunResult Run(double d, bool fr)
            {
                var ion = O("model", "mpi", "sigmaK", 0.0, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "electronDensityM3", d, "collisionTimeS", 20e-15, "recombinationTimeS", 1e30, "avalanche", false, "frequencyResolved", fr);
                var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, 1.45)));
                o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "gaussian", "w0M", 1.5e-3),
                    "transverse", O("model", "radial", "points", 32, "radiusM", 5e-3), "ionization", ion)));
                var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-10));
                run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 10e-15, "energyJ", 1e-9));
                return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
            }
            var with = Run(rho, true); var without = Run(0, true); var old = Run(rho, false);
            var g = with.Input.Grid; double num = 0, den = 0;
            for (int j = 0; j < g.N; j++)
            {
                if (!(g.OmegaAbsolute[j] > 0)) continue;
                double pw = with.Input.Ax[j].Magnitude * with.Input.Ax[j].Magnitude, f = DrudeFactor(rho, n0, g.OmegaAbsolute[j], nu, L).Magnitude;
                num += pw * f * f; den += pw;
            }
            double expected = num / den, got = with.Output.TotalEnergyJ() / without.Output.TotalEnergyJ(), gotOld = old.Output.TotalEnergyJ() / without.Output.TotalEnergyJ();
            Assert.Close(expected, got, 1e-7, 0, "energy transmission of the plasma, spatial model");
            Assert.Greater(Math.Abs(gotOld / expected - 1), 1e-3, "the carrier-frequency value would differ (this test can tell them apart)");
        }

        [Test(Reference = "narrow-band limit: the frequency-resolved operator tends to the carrier value as the bandwidth goes to zero; R(ω0) = 1", Tolerance = "1e-15; difference halves with the bandwidth")]
        public void Plasma_FrequencyResolved_TendsToTheCarrierValue_ForNarrowSpectra()
        {
            var pl = new PlasmaResponse { CollisionTimeS = 20e-15 };
            double w0 = W(800e-9);
            Assert.Close(1, pl.Spectral(w0, w0).Real, 0, 1e-15, "R(ω0), real part"); Assert.Close(0, pl.Spectral(w0, w0).Imaginary, 0, 1e-15, "R(ω0), imaginary part");
            Assert.Close(0, pl.Spectral(-w0, w0).Magnitude, 0, 0, "no negative frequencies");
            // the output of the two operators differs at first order in the bandwidth: 40 fs against 80 fs
            double Diff(double fwhm)
            {
                var a = PreparedPlasma(1e23, 0.003, fwhm, false); var b = PreparedPlasma(1e23, 0.003, fwhm, false, false);
                double d = 0, n = 0; for (int j = 0; j < a.Output.Ax.Length; j++) { var x = a.Output.Ax[j] - b.Output.Ax[j]; d += x.Magnitude * x.Magnitude; n += a.Output.Ax[j].Magnitude * a.Output.Ax[j].Magnitude; }
                return Math.Sqrt(d / n);
            }
            double d40 = Diff(40e-15), d80 = Diff(80e-15);
            Assert.Close(2, d40 / d80, 0.1, 0, "difference between the two operators scales with the bandwidth");
            Assert.Less(d80, 0.05, "and is small for an 80 fs pulse");
        }

        [Test(Reference = "cross-check: the envelope model against the carrier-resolved field model, same operator", Tolerance = "blueshift 2 %, energy 1 %, density 1e-4")]
        public void Plasma_EnvelopeAgreesWithCarrierResolved_ForA10FsMidInfraredPulse()
        {
            // 10 fs, 2 µm pulse in argon (MPI rate of order 4, so both models share the rate: PPT and ADK change to the quasi-static rate in carrier mode).
            // The blueshift (12 % of the carrier at 2 cm without the 1/ω² dependence, 7 % with it) and the ionisation loss agree between the models.
            foreach (double L in new[] { 0.02, 0.1 })
            {
                var e = IonisingGas(false, true, L); var c = IonisingGas(true, true, L);
                double w0 = e.Input.Grid.ReportOmega;
                double se = (SpectralCentroid(e.Output) - SpectralCentroid(e.Input)) / w0, sc = (SpectralCentroid(c.Output) - SpectralCentroid(c.Input)) / w0;
                double le = 1 - e.Output.TotalEnergyJ() / e.Input.TotalEnergyJ(), lc = 1 - c.Output.TotalEnergyJ() / c.Input.TotalEnergyJ();
                Assert.Greater(se, 0.05, "blueshift (fraction of the carrier) at L = " + L);
                Assert.Close(sc, se, 0.02, 0, "blueshift, envelope vs carrier-resolved, L = " + L);
                Assert.Close(lc, le, 0.01, 0, "energy loss, envelope vs carrier-resolved, L = " + L);
                Assert.Close(e.Records[0].Values["peakElectronDensityM3"], c.Records[0].Values["peakElectronDensityM3"], 1e-4, 0, "peak electron density");
                var o = IonisingGas(false, false, L);
                double so = (SpectralCentroid(o.Output) - SpectralCentroid(o.Input)) / w0;
                Assert.Greater(Math.Abs(so / se - 1), 0.2, "the carrier-frequency Drude term overestimates the blueshift (L = " + L + ")");
            }
        }

            private static RunResult SpatialCell(string equation, bool plasma, double energy)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "fil", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0))));
            var el = O("id", "cell", "type", "bulk", "material", "argon", "lengthM", 0.02, "beam", O("kind", "gaussian", "w0M", 30e-6, "zWaistM", 0.01),
                "transverse", O("model", "radial", "points", 64, "radiusM", 0.4e-3, "equation", equation));
            if (plasma) el.Set("ionization", true);
            o.Set("elements", A(el));
            var run = O("format", "ultrafast-run", "version", 2);
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 40e-15, "energyJ", energy));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        [Test(Slow = true, Reference = "cross-check: the envelope model for paraxial beams", Tolerance = "1e-06, 1 %")]
        public void Uppe_AgreesWithEnvelopeForParaxialBeams_AndPlasmaClampsTheFocus()
        {
            var env = SpatialCell("envelope", false, 2e-5); var up = SpatialCell("uppe", false, 2e-5);
            Assert.Close(env.Records[0].BIntegralRad, up.Records[0].BIntegralRad, 0.01, 0, "UPPE = envelope coupling for a paraxial (w0 = 30 um) beam");
            Assert.Close(env.Output.TotalEnergyJ(), up.Output.TotalEnergyJ(), 1e-6, 0, "energy");
            var kerrOnly = SpatialCell("uppe", false, 2e-4); var withPlasma = SpatialCell("uppe", true, 2e-4);
            Assert.Greater(withPlasma.Records[0].Values["peakElectronDensityM3"], 1e21, "plasma at the focus");
            Assert.Less(withPlasma.Records[0].Values["peakFluenceOutJPerM2"], kerrOnly.Records[0].Values["peakFluenceOutJPerM2"], "plasma defocusing lowers the peak fluence");
            Assert.Less(withPlasma.Output.TotalEnergyJ(), kerrOnly.Output.TotalEnergyJ(), "ionisation losses");
        }
    }
}
