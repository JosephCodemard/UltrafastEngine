// BirthPhaseTests.cs -- the birth phase of tunnelling electrons in the drift energy (WP P13; Physics/Ionization.cs, BirthPhase and
// PlasmaResponse.Run). Reference: Corkum, Phys. Rev. Lett. 71, 1994 (1993): an electron born at rest at phase φ0 of E0 cos(ωt) keeps the
// drift energy 2 U_p sin²φ0, U_p = e² E0² / (4 m ω²).
//
// Class BirthPhaseTests:
//   DriftFraction_TendsToTheTunnelLimit_AndIsOneForAUniformBirthPhase   f against 3F/κ³ and the table against the quadrature
//   CarrierResolvedAdk_TakesTheCorkumDriftEnergyPerElectron              the carrier-resolved model (birth phase from the field) against Corkum
//   EnvelopeAdk_TakesTheSameDriftEnergyAsTheCarrierResolvedModel         the envelope model with the birth-phase weighting against it
using System;
using System.Linq;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class BirthPhaseTests
    {
        private const double Qe = 1.602176634e-19, Me = 9.1093837015e-31, Eps0 = 8.8541878128e-12, Cc = 2.99792458e8;
        private const double FieldAu = 5.14220674763e11, IpAr = 15.760;

        [Test(Reference = "tunnel limit of the Corkum birth-phase average: f = <2 sin²φ0> -> 3F/κ³ (ADK exponent at the crest, Gaussian of variance 3F/(2κ³)); f = 1 without a static rate", Tolerance = "the ratio tends to 1 linearly in F (2 % at F = 0.002 a.u.); table 1e-4")]
        public void DriftFraction_TendsToTheTunnelLimit_AndIsOneForAUniformBirthPhase()
        {
            var adk = new AdkRate(IpAr, 1, 1);
            double kappa3 = Math.Pow(2 * IpAr * Qe / 4.3597447222071e-18, 1.5);
            double Ratio(double F) => BirthPhase.DriftFraction(adk, F * FieldAu) / (3 * F / kappa3);
            double r1 = Ratio(0.002), r2 = Ratio(0.004), r3 = Ratio(0.008);
            Assert.Close(1, r1, 0.02, 0, "f / (3F/κ³) at F = 0.002 a.u.");
            Assert.Close(2, (r3 - 1) / (r2 - 1), 0.25, 0, "the departure from the limit is linear in F (next order of the crest expansion)");
            // at 1e14 W/cm² (F = 0.053 a.u.) argon electrons keep a small share of U_p; the quadrature is a probability average, so 0 < f < 2
            double f14 = BirthPhase.DriftFraction(adk, Math.Sqrt(2 * 1e18 / (Cc * Eps0)));
            Assert.Greater(f14, 0.05, "f at 1e14 W/cm²"); Assert.Less(f14, 0.3, "f at 1e14 W/cm²");
            // a rate without a static limit is cycle averaged: a uniform birth phase
            Assert.Close(1, BirthPhase.DriftFraction(new MpiRate(1e-100, 4, IpAr), 1e10), 0, 0, "MPI");
            // the table (ln f linear between nodes of ln I) against the quadrature
            var tab = BirthPhase.Table(adk, 1.0);
            foreach (double I in new[] { 3.3e16, 1.7e17, 8.1e17, 2.9e18, 1.3e19 })
                Assert.Close(BirthPhase.DriftFraction(adk, Math.Sqrt(2 * I / (Cc * Eps0))), BirthPhase.FromTable(tab, I), 1e-4, 0, "table at I = " + I.ToString("G3"));
        }

        /// <summary>Argon (1 bar, no Kerr, no collisions, no avalanche) in a 20 µm cell: a 2 µm, 30 fs pulse at about 1e14 W/cm², ADK rate.</summary>
        private static RunResult Cell(bool carrier, string model = "adk", bool freqResolved = true, double energyJ = 3.2e-3, bool absorption = true, int harmonic = 3)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "argon", "lengthM", 2e-5, "beam", O("kind", "constant", "areaM2", 1e-7),
                "ionization", O("model", model, "avalanche", false, "frequencyResolved", freqResolved, "recombinationTimeS", 1e30, "collisionTimeS", 1e-3, "skipNegligible", false, "absorption", absorption))));
            var run = O("format", "ultrafast-run", "version", 2, "physics", carrier ? O("selfSteepening", false, "fieldMode", "carrier", "fieldHarmonic", harmonic) : O("selfSteepening", false), "stepper", O("tolerance", 1e-10));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 30e-15, "energyJ", energyJ));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        /// <summary>Energy taken per electron born (eV): (E_in - E_out) / (ρ_final A L).</summary>
        private static double LossPerElectronEv(RunResult r) => (r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ()) / (r.Records[0].Values["peakElectronDensityM3"] * 1e-7 * 2e-5) / Qe;

        /// <summary>The Corkum expectation from the input pulse: Ip plus the birth-weighted mean of f U_p (f = 1: a uniform birth phase), eV.</summary>
        private static double ExpectedEv(RunResult r, bool uniform)
        {
            var adk = new AdkRate(IpAr, 1, 1); double w0 = r.Input.Grid.ReportOmega, num = 0, den = 0;
            foreach (var p in PulseMetrics.TemporalPower(r.Input))
            {
                double I = p / 1e-7, w = adk.Rate(I); if (!(w > 0)) continue;
                double up = Qe * Qe * I / (2 * Cc * Eps0 * Me * w0 * w0), f = uniform ? 1 : BirthPhase.DriftFraction(adk, Math.Sqrt(2 * I / (Cc * Eps0)));
                num += w * f * up; den += w;
            }
            return IpAr + num / den / Qe;
        }

        [Test(Reference = "Corkum, Phys. Rev. Lett. 71, 1994 (1993): drift energy 2 U_p sin²φ0 per electron born at phase φ0; carrier-resolved ADK resolves φ0 from the field", Tolerance = "drift 3 % at fieldHarmonic 24, error falls about 4x per doubling; Ip 1 %")]
        public void CarrierResolvedAdk_TakesTheCorkumDriftEnergyPerElectron()
        {
            // absorption: false leaves the drift energy alone (it comes from the real part of the Drude operator). The births of one crest last
            // sigma = sqrt(3F/2κ³) = 0.25 rad of the cycle; the default grid (fieldHarmonic 3) samples the cycle about 11 times, so the births sit
            // up to half a sample off the crest and keep 2 U_p sin²(ω0 dt / 2) more: the error falls as dt², 3.7 / 0.94 / 0.25 / 0.08 eV at 3 / 6 / 12 / 24.
            var errs = new[] { 6, 12, 24 }.Select(h => { var r = Cell(true, absorption: false, harmonic: h); return (r, err: LossPerElectronEv(r) - (ExpectedEv(r, false) - IpAr)); }).ToArray();
            var fine = errs[2].r; double corkum = ExpectedEv(fine, false) - IpAr, uniform = ExpectedEv(fine, true) - IpAr;
            Assert.Greater(uniform / corkum, 5, "the test can tell the birth phase (uniform against crest-weighted drift energy)");
            Assert.Close(corkum, LossPerElectronEv(fine), 0.03, 0, "carrier-resolved drift energy per electron against <f U_p> (eV), fieldHarmonic 24");
            Assert.Greater(errs[0].err / errs[1].err, 2.5, "the error falls with the sampling of the cycle (6 -> 12)");
            Assert.Greater(errs[1].err / errs[2].err, 2.5, "the error falls with the sampling of the cycle (12 -> 24)");
            // with the ionisation energy: Ip per electron on top (the crests' ionisation power is divided by the instantaneous intensity)
            var full = Cell(true, harmonic: 12); var drift = errs[1].r;
            Assert.Close(IpAr, LossPerElectronEv(full) - LossPerElectronEv(drift), 0.01, 0, "ionisation energy per electron, carrier-resolved (eV)");
        }

        /// <summary>A 20 µm gas cell like <see cref="Cell"/> with the material, collision time and transverse model as arguments (WP fix-8a).</summary>
        private static RunResult GasCell(Serialization.JsonObject material, bool carrier, int harmonic, double collisionTimeS, Serialization.JsonObject transverse = null, double energyJ = 3.2e-3, bool absorption = true, bool frequencyResolved = true, int gridN = 0)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", material));
            var el = O("id", "cell", "type", "bulk", "material", "gas", "lengthM", 2e-5,
                "ionization", O("model", "adk", "avalanche", false, "recombinationTimeS", 1e30, "collisionTimeS", collisionTimeS, "skipNegligible", false, "absorption", absorption, "frequencyResolved", frequencyResolved));
            if (transverse != null) { el.Set("beam", O("kind", "gaussian", "w0M", Math.Sqrt(2e-7 / Math.PI))); el.Set("transverse", transverse); }
            else el.Set("beam", O("kind", "constant", "areaM2", 1e-7));
            o.Set("elements", A(el));
            var run = O("format", "ultrafast-run", "version", 2, "physics", carrier ? O("selfSteepening", false, "fieldMode", "carrier", "fieldHarmonic", harmonic) : O("selfSteepening", false), "stepper", O("tolerance", 1e-10));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 30e-15, "energyJ", energyJ));
            if (gridN > 0) run.Set("grid", O("auto", false, "n", gridN, "windowS", 1e-12));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static double Absorbed(RunResult r) => r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ();

        /// <summary>Energy taken per electron of the final density (eV) in <see cref="GasCell"/> (1-D: area 1e-7 m^2, 20 um).</summary>
        private static double PerElectronEv(RunResult r) => Absorbed(r) / (r.Records[0].Values["peakElectronDensityM3"] * 1e-7 * 2e-5) / Qe;

        /// <summary>WP fix-8a (open item of WP P13): the envelope model at a finite collision time. Per electron it books Ip, the birth term
        /// (the Corkum drift with the collision factor kappa) and the inverse bremsstrahlung of the Drude operator, int sigma rho I dt / rho_final,
        /// sigma = k0 omega0 tau_c / (n0 rho_c (1 + omega0^2 tau_c^2)) (Couairon &amp; Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 15), here
        /// integrated on a 0.01 fs step. The birth term is checked against the carrier-resolved model, which resolves the birth phase from the
        /// field. The run uses a 0.24 fs grid: the density history (PlasmaResponse.History) gives each sample the density before that sample's
        /// ionisation, half a sample late, which costs 8 % of the inverse bremsstrahlung on the default 2.5 fs grid of this pulse (limitations.md).
        /// Measured on the 0.24 fs grid: 1.8 % low at 10 fs, 3.6 % at 2 fs; of that, 0.6 % is the remaining lag (0.06 fs grid), 1.2 % at 2 fs the
        /// frequency-resolved operator (the carrier-value one is closer), and the rest (1.8 % at 2 fs, growing with the absorbed energy) was not
        /// separated.</summary>
        [Test(Reference = "Drude inverse bremsstrahlung sigma rho I (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007)); birth term against the carrier-resolved model", Tolerance = "inverse bremsstrahlung 4 %; birth term 0.3 eV")]
        public void EnvelopeAdk_AtAFiniteCollisionTime_BooksIpTheBirthTermAndTheDrudeAbsorption()
        {
            var ar = O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0);
            var adk = new AdkRate(IpAr, 1, 1);
            foreach (double tc in new[] { 10e-15, 2e-15 })   // omega0 tau_c = 9.4 and 1.9 at 2 um
            {
                var full = GasCell(ar, false, 0, tc, gridN: 4096); var birth = GasCell(ar, false, 0, tc, absorption: false, gridN: 4096);
                Assert.Less(full.Input.Grid.DTime, 0.25e-15, "a fine grid");
                double w0 = full.Input.Grid.ReportOmega;
                double rhoc = Eps0 * Me * w0 * w0 / (Qe * Qe), sigma = w0 / Cc * w0 * tc / (rhoc * (1 + w0 * w0 * tc * tc));
                double ion = 0, ib = 0;   // ionised fraction and inverse bremsstrahlung per neutral (J) along the Gaussian input
                double fw = 30e-15, p0 = 3.2e-3 * Math.Sqrt(4 * Math.Log(2) / Math.PI) / fw, h = 0.01e-15;
                for (double t = -3 * fw; t < 3 * fw; t += h) { double I = p0 * Math.Exp(-4 * Math.Log(2) * t * t / (fw * fw)) / 1e-7, dn = adk.Rate(I) * h; ib += sigma * (ion + 0.5 * dn) * I * h; ion += dn; }
                double ibEv = ib / ion / Qe;
                Assert.Greater(ibEv, 5 * IpAr, "the collisions dominate the absorbed energy at tau_c = " + tc);
                Assert.Close(ibEv, PerElectronEv(full) - IpAr - PerElectronEv(birth), 0.04, 0, "inverse bremsstrahlung per electron (eV), tau_c = " + tc);
                var carrierBirth = GasCell(ar, true, 24, tc, absorption: false);
                Assert.Close(PerElectronEv(carrierBirth), PerElectronEv(birth), 0, 0.3, "birth term per electron (eV) against the carrier-resolved model, tau_c = " + tc);
            }
        }

        /// <summary>WP fix-8a (open item of WP P13): air ionises as two channels (N2, O2), each with its own drift-energy table.</summary>
        [Test(Reference = "carrier-resolved ADK in air (two channels, birth phase from the field) against the envelope model's per-channel Corkum weighting", Tolerance = "3 % in the energy per electron; density 6 % (the ADK cycle average)")]
        public void EnvelopeAdk_InAir_TwoChannels_AbsorbWhatTheCarrierResolvedModelAbsorbs()
        {
            var air = O("gas", O("species", "air", "pressureBar", 1.0), "n2", 0.0);
            var e = GasCell(air, false, 0, 1e-3); var c = GasCell(air, true, 24, 1e-3);
            // the envelope's cycle-averaged ADK, sqrt(3F / (pi kappa^3)) W_static(E0), is above the exact phase average of W_static(E0 |cos phi|)
            // by 1.2 % for Ar, 1.8 % for N2 and 5.0 % for O2 at 1e14 W/cm^2 (next order in F / kappa^3): the densities differ by that, not the drift
            Assert.Close(c.Records[0].Values["peakElectronDensityM3"], e.Records[0].Values["peakElectronDensityM3"], 0.06, 0, "electron density");
            Assert.Close(PerElectronEv(c), PerElectronEv(e), 0.03, 0, "energy per electron (eV), envelope against carrier-resolved, air");
        }

        /// <summary>WP fix-8a (open item of WP P13): the spatial (radial) model books Ip + f U_p per electron at each radius. For a thin cell
        /// (no diffraction, no depletion) its absorbed energy over the 1-D model's at the same peak intensity is the ratio of the integrals
        /// int 2 pi r dr int W(I(r, t)) (Ip + f U_p) dt / (A int W(I(0, t)) (Ip + f U_p) dt), with I(r, t) = I(t) exp(-2 r^2 / w^2).</summary>
        [Test(Reference = "Corkum 1993 Ip + f U_p per electron, ADK rate (Ammosov, Delone & Krainov 1986), integrated over a Gaussian beam", Tolerance = "2 %")]
        public void SpatialAdk_BooksIpPlusTheCorkumDriftEnergyAcrossTheBeam()
        {
            var ar = O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0);
            double area = 1e-7, w = Math.Sqrt(2 * area / Math.PI);
            var one = GasCell(ar, false, 0, 1e-3);
            var sp = GasCell(ar, false, 0, 1e-3, O("model", "radial", "points", 96, "radiusM", 2.5 * w));
            var adk = new AdkRate(IpAr, 1, 1); double w0 = one.Input.Grid.ReportOmega;
            double PerTime(double I) { double rate = adk.Rate(I); if (!(rate > 0)) return 0; double up = Qe * Qe * I / (2 * Cc * Eps0 * Me * w0 * w0); return rate * (IpAr * Qe + BirthPhase.DriftFraction(adk, Math.Sqrt(2 * I / (Cc * Eps0))) * up); }
            var power = PulseMetrics.TemporalPower(one.Input);
            double onAxis = 0; foreach (var p in power) onAxis += PerTime(p / area);
            double beam = 0; int nr = 400; double rmax = 1.2 * w, dr = rmax / nr;
            for (int k = 0; k < nr; k++)
            {
                double r = (k + 0.5) * dr, s = 0, fall = Math.Exp(-2 * r * r / (w * w));
                foreach (var p in power) s += PerTime(p / area * fall);
                beam += 2 * Math.PI * r * dr * s;
            }
            double expected = beam / (area * onAxis);
            Assert.Less(expected, 0.3, "ionisation is confined to the beam core");
            Assert.Close(expected, Absorbed(sp) / Absorbed(one), 0.02, 0, "absorbed energy of the Gaussian beam over the 1-D cell");
        }

        /// <summary>WP fix-8a (open item of WP P13): the default fieldHarmonic 3 books about twice the drift energy with no warning. The run now
        /// warns below 33 samples per cycle (an excess above 10 %) with the estimate 110 / S^2 of the excess, which is checked here against the measured excess.</summary>
        [Test(Reference = "Corkum 1993 drift energy <f U_p> per electron; excess from births off the crest ~ 110 / S^2 at S samples per cycle (dt^2 law of the test above)", Tolerance = "estimate within 30 % of the measured excess")]
        public void CarrierResolvedAdk_OnACoarseGrid_WarnsWithTheDriftEnergyExcess()
        {
            var coarse = Cell(true, absorption: false, harmonic: 6);
            double s = coarse.Records[0].Values["fieldSamplesPerCycle"];
            Assert.Less(s, 33, "fieldHarmonic 6 samples the cycle less than 33 times");
            foreach (int h in new[] { 3, 6, 12 })   // measured excess 0.97 / 0.25 / 0.066 (WP P13); 110 / S^2 gives 0.97 / 0.24 / 0.061
            {
                var r = h == 6 ? coarse : Cell(true, absorption: false, harmonic: h);
                double sh = r.Records[0].Values["fieldSamplesPerCycle"], corkum = ExpectedEv(r, false) - IpAr, excess = LossPerElectronEv(r) / corkum - 1;
                Assert.Close(110 / (sh * sh), excess, 0.3, 0, "the warning's estimate of the excess drift energy, fieldHarmonic " + h);
            }
            Assert.True(coarse.Warnings.Any(w => w.Contains("field samples per optical cycle") && w.Contains("fieldHarmonic")), "warned, with the fix");
            var def = Cell(true, absorption: false);
            Assert.True(def.Warnings.Any(w => w.Contains("field samples per optical cycle")), "the default fieldHarmonic 3 warns");
            var fine = Cell(true, absorption: false, harmonic: 24);
            Assert.Greater(fine.Records[0].Values["fieldSamplesPerCycle"], 33, "fieldHarmonic 24");
            Assert.False(fine.Warnings.Any(w => w.Contains("field samples per optical cycle")), "no warning on a fine grid");
            Assert.False(Cell(false).Warnings.Any(w => w.Contains("field samples per optical cycle")), "no warning in the envelope model");
            var mo = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            mo.Set("elements", A(O("id", "cell", "type", "bulk", "material", "argon", "lengthM", 2e-5, "beam", O("kind", "constant", "areaM2", 1e-7),
                "ionization", O("model", "mpi", "photons", 4, "sigmaK", 1e11 / Math.Pow(1e18, 4), "avalanche", false, "recombinationTimeS", 1e30, "collisionTimeS", 1e-3, "skipNegligible", false))));
            var mr = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false, "fieldMode", "carrier"));
            mr.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 30e-15, "energyJ", 3.2e-3));
            var mpi = Simulation.Run(SystemDescription.FromJson(mo), Specs.RunSpec.FromJson(mr));
            Assert.Greater(mpi.Records[0].Values["peakElectronDensityM3"], 1e20, "MPI made electrons");
            Assert.False(mpi.Warnings.Any(w => w.Contains("field samples per optical cycle")), "no warning for a cycle-averaged rate (MPI)");
        }

        [Test(Reference = "the envelope model with the quasi-static birth-phase weighting books the drift energy of the carrier-resolved model (Corkum 1993)", Tolerance = "3 % in the energy per electron; 2 % in the density")]
        public void EnvelopeAdk_TakesTheSameDriftEnergyAsTheCarrierResolvedModel()
        {
            var e = Cell(false); var c = Cell(true, harmonic: 24); var ed = Cell(false, absorption: false); var cd = Cell(true, absorption: false, harmonic: 24);
            Assert.Close(c.Records[0].Values["peakElectronDensityM3"], e.Records[0].Values["peakElectronDensityM3"], 0.02, 0, "electron density, envelope (cycle-averaged ADK) against carrier-resolved (quasi-static)");
            Assert.Close(LossPerElectronEv(c), LossPerElectronEv(e), 0.03, 0, "energy per electron, envelope against carrier-resolved (eV)");
            Assert.Close(LossPerElectronEv(cd), LossPerElectronEv(ed), 0.06, 0, "drift energy per electron, envelope against carrier-resolved (eV)");
            Assert.Close(ExpectedEv(e, false), LossPerElectronEv(e), 0.02, 0, "envelope energy per electron against Ip + <f U_p> (eV)");
            // the carrier-value Drude operator books no drift energy: the ionisation energy alone, as before
            Assert.Close(IpAr, LossPerElectronEv(Cell(false, freqResolved: false)), 0.02, 0, "frequencyResolved: false takes Ip per electron (eV)");
        }
    }
}
