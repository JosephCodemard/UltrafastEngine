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
            // sigma = sqrt(3F/2κ³) = 0.25 rad of the cycle; the default grid (fieldHarmonic 3) samples the cycle about 8 times, so the births sit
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
