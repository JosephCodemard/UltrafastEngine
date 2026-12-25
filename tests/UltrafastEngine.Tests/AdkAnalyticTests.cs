// AdkAnalyticTests: the ADK rate of the engine against the exact tunnelling limit of hydrogen 1s, and the ADK and PPT rates against Luna.jl's regression numbers (helium, argon).
// Classes: AdkAnalyticTests.
// Hydrogen 1s (Z = 1, l = 0, Ip = 0.5 Eh, kappa = 1, n* = 1): the ADK coefficient C^2 = 2^(2n*) / (n* Gamma(n*+l*+1) Gamma(n*-l*)) with l* = n* - 1 = 0 is 4, and the
// static rate W = C^2 Ip (2 kappa^3 / F)^(2n*-1) exp(-2 kappa^3 / (3F)) reduces to W = (4 / F) exp(-2 / (3F)) in atomic units (Landau & Lifshitz, Quantum Mechanics,
// section 77, problem 2: the leading term of the exact static ionisation rate of hydrogen in a weak field F; the exact rate has relative corrections of order F, about
// 2-5 % at F = 0.02-0.05, which are NOT part of the ADK formula and are not gated here). The cycle-averaged rate is the static rate times sqrt(3 F / (pi kappa^3)).
// Helium: Luna.jl test/test_ionisation.jl (fetched 2026-12-21, https://github.com/LupoLab/Luna.jl) asserts ionrate_ADK(:He, 1e10) = 2 * 1.2416371415312408e-18 and
// ionrate_ADK(:He, 2e10) = 2 * 1.0772390893742478 (per second, static, field in V/m). Luna.jl src/Ionisation.jl (same date) builds the rate with occupancy 2 and
// C^2 = 2^(2n*) / (n* Gamma(n*+1) Gamma(n*)), i.e. l* = 0 in the Gamma functions where the engine (and Ammosov-Delone-Krainov, l* = n* - 1) uses Gamma(2n*) Gamma(1).
// The Luna / engine ratio equals (occupancy 2) x (C^2 ratio) = 1.565 to 1e-6 at Luna's Ip: a convention difference, not an error of the engine's hydrogen limit.
// Argon (l = 1): Luna also leaves out f(l, m) = 2l + 1; PPT helium at 800 nm: the conventions are listed at the test.
using System;
using UltrafastEngine.Physics;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class AdkAnalyticTests
    {
        private const double HartreeEv = 27.211386246, AuField = 5.14220674763e11, AuTime = 2.4188843265857e-17;

        [Test(Reference = "Hydrogen 1s weak-field tunnelling limit W = (4/F) exp(-2/(3F)) (a.u.), Landau & Lifshitz QM sect. 77; ADK with n* = 1 reduces to it exactly", Tolerance = "1e-6 (static), 1e-6 (cycle-averaged factor)")]
        public void Adk_Hydrogen1s_EqualsTheTunnellingLimit()
        {
            var adk = new AdkRate(0.5 * HartreeEv, 1, 0);
            foreach (double f in new[] { 0.02, 0.035, 0.05 })
            {
                double expected = 4 / f * Math.Exp(-2 / (3 * f)) / AuTime;
                double got = adk.StaticRate(f * AuField);
                Console.WriteLine($"    F = {f}: engine {got:E6} /s, analytic {expected:E6} /s, ratio {got / expected:F8}");
                Assert.Close(expected, got, 1e-6, 0, "static rate at F = " + f);
                // cycle-averaged form: amplitude F, I = (1/2) c eps0 E^2 (n0 = 1)
                double e = f * AuField, intensity = 0.5 * 299792458.0 * 8.8541878128e-12 * e * e;
                Assert.Close(expected * Math.Sqrt(3 * f / Math.PI), adk.Rate(intensity), 1e-6, 0, "cycle-averaged rate at F = " + f);
            }
        }

        [Test(Reference = "Luna.jl test/test_ionisation.jl: ionrate_ADK(:He, 1e10 V/m) = 2*1.2416371415312408e-18 /s, ionrate_ADK(:He, 2e10 V/m) = 2*1.0772390893742478 /s (fetched 2026-12-21)", Tolerance = "1e-6 after the two convention factors (occupancy 2, C^2 with l* = 0), at Luna's Ip 0.9036 Eh")]
        public void Adk_Helium_DiffersFromLunaByTheStatedConventionsOnly()
        {
            double ip = 0.9036 * HartreeEv, kappa   // Luna's Ip (src/PhysData.jl): with the NIST 24.587387 eV the exponent moves the ratio by 0.4 %
             = Math.Sqrt(2 * ip / HartreeEv), ns = 1 / kappa;
            // C^2 of Luna (Gamma(n*+1) Gamma(n*)) over C^2 of the engine (Gamma(2n*) Gamma(1))
            double c2Ratio = Math.Exp(Gamma(2 * ns) - Gamma(ns + 1) - Gamma(ns));
            var adk = new AdkRate(ip, 1, 0);
            foreach (var (field, luna) in new[] { (1e10, 2 * 1.2416371415312408e-18), (2e10, 2 * 1.0772390893742478) })
            {
                double engine = adk.StaticRate(field);
                Console.WriteLine($"    E = {field:E1} V/m: engine {engine:E6}, Luna {luna:E6}, ratio {luna / engine:F4}; occupancy 2 x C^2 ratio {2 * c2Ratio:F4}");
                Assert.Close(2 * c2Ratio, luna / engine, 1e-6, 0, "Luna / engine = occupancy x C^2 ratio at " + field);
                Assert.True(luna / engine > 1.5 && luna / engine < 1.6, "the finding: Luna is 1.56 above the engine");
            }
        }

        [Test(Reference = "Luna.jl test/test_ionisation.jl: ionrate_ADK(:Ar, 7e9 V/m) = 2*2.4422306306649472e-08 /s, ionrate_ADK(:Ar, 8e9 V/m) = 2*4.494711488416766e-05 /s; Ip(Ar) = 0.5792 Eh (Luna src/PhysData.jl; fetched 2026-12-24)", Tolerance = "1e-6 after the three convention factors (occupancy 2, l* = 0 in C^2, no f(l, m) = 2l + 1)")]
        public void Adk_Argon3p_DiffersFromLunaByTheStatedConventionsOnly()
        {
            // Luna's ADK rate is occupancy x C^2(l* = 0) x Ip (2 kappa^3 / F)^(2n*-1) exp(-2 kappa^3 / (3F)) for every gas: it has no angular factor.
            // The engine follows Ammosov, Delone and Krainov (Sov. Phys. JETP 64, 1191 (1986)) for the m = 0 sublevel of the 3p shell: C^2 with l* = n* - 1 and f(l = 1, m = 0) = 3.
            // So Luna / engine = 2 x C^2(Luna) / (3 C^2(engine)) = 2 / (3 x 1.0726). Both use the same exponent and power: the ratio does not depend on the field.
            double ip = 0.5792 * HartreeEv, ns = 1 / Math.Sqrt(2 * 0.5792);
            double c2LunaOverEngine = Math.Exp(Gamma(2 * ns) - Gamma(ns + 1) - Gamma(ns));   // Gamma(n*+l*+1) Gamma(n*-l*) with l* = n*-1 is Gamma(2n*) Gamma(1)
            var adk = new AdkRate(ip, 1, 1);
            foreach (var (field, luna) in new[] { (7e9, 2 * 2.4422306306649472e-08), (8e9, 2 * 4.494711488416766e-05) })
            {
                double engine = adk.StaticRate(field), expected = 2 * c2LunaOverEngine / 3;
                Console.WriteLine($"    Ar E = {field:E1} V/m: engine {engine:E6} /s, Luna {luna:E6} /s, ratio {luna / engine:F6}; conventions {expected:F6}");
                Assert.Close(expected, luna / engine, 1e-6, 0, "Luna / engine = occupancy x C^2 ratio / (2l+1) at " + field);
            }
        }

        [Test(Reference = "Luna.jl test/test_ionisation.jl: ionrate_PPT(:He, 800 nm, 1e10 V/m; dipole_corr=false) = 2*1.40432138471583e-5 /s and (1.3e10 V/m) = 2*0.04517809797503506 /s at rtol 1e-3; Stark shift Ip + (alpha_He - alpha_He+) E^2 / 2 with 1.3207 and 0.2811 a.u. (Luna src/Ionisation.jl, src/PhysData.jl; fetched 2026-12-24)", Tolerance = "1e-5 after the stated conventions (Luna sums its series to rtol 1e-6; Luna itself asserts these values to 1e-3)")]
        public void Ppt_Helium800nm_EqualsLunaAfterTheStatedConventions()
        {
            // The engine's PPT rate (Ionization.cs PptRate.Rate) is cycle averaged, per electron, with Popov's Coulomb factor (1 + 2 gamma / e)^(-2n*)
            // (Popov, Phys. Usp. 47, 855 (2004)). Luna's ionrate_PPT (Bergé et al., Rep. Prog. Phys. 70, 1633 (2007), eq. A14) is the same expression
            // with three differences, all of convention: (1) occupancy 2; (2) the cycle-averaging factor removed, i.e. multiplied by sqrt(pi kappa^3 / (3F));
            // (3) the Coulomb factor (1 + gamma^2)^(-n*) of Ilkov, Decker and Chin (J. Phys. B 25, 4005 (1992)). Luna's default Stark shift moves Ip to
            // Ip + (alpha_atom - alpha_ion) F^2 / 2: the engine rate is evaluated at that Ip (the engine itself has no Stark shift). Same prefactor
            // 4 sqrt(2) / pi C^2 (2l + 1) Ip, same exponent, same multiphoton sum (Dawson function); helium has l = 0, so Luna's m sum has one term.
            // Without (3) the engine is 6.4 % above Luna at 1e10 V/m (gamma = 3.9) and 1.8 % below at 1.3e10 V/m: that is the size of the convention.
            // Measured agreement after the conversion: 1e-6 (Luna sums its series to rtol 1e-6); the gate is 1e-5, inside the 1e-3 Luna asserts.
            const double ipAu = 0.9036, dAlphaAu = 1.3207 - 0.2811, lambda = 800e-9, c = 299792458.0, eps0 = 8.8541878128e-12;
            double omega = 2 * Math.PI * c / lambda, omegaAu = omega * AuTime;
            foreach (var (field, luna) in new[] { (1e10, 2 * 1.40432138471583e-5), (1.3e10, 2 * 0.04517809797503506) })
            {
                double f = field / AuField, ip = ipAu + dAlphaAu * f * f / 2, kappa = Math.Sqrt(2 * ip), ns = 1 / kappa, gamma = omegaAu * kappa / f;
                var ppt = new PptRate(ip * HartreeEv, omega, 1, 0, 1);
                double engine = ppt.Rate(0.5 * c * eps0 * field * field);
                double coulomb = Math.Pow(1 + gamma * gamma, -ns) / Math.Pow(1 + 2 * gamma / Math.E, -2 * ns);
                double expected = 2 * engine * Math.Sqrt(Math.PI * kappa * kappa * kappa / (3 * f)) * coulomb;
                Console.WriteLine($"    He E = {field:E2} V/m (gamma {gamma:F3}): engine (cycle averaged) {engine:E6} /s, converted {expected:E6} /s, Luna {luna:E6} /s, ratio {expected / luna:F6}; Coulomb factor ratio {coulomb:F4}");
                Assert.Close(luna, expected, 1e-5, 0, "PPT helium at " + field + " V/m after the stated conventions");
            }
        }

        // ln Gamma by the Lanczos form of the engine's own helper would be circular: use Stirling with recurrence (accurate to 1e-10 for x > 8 after shifting)
        private static double Gamma(double x)
        {
            double shift = 0; while (x < 12) { shift -= Math.Log(x); x += 1; }
            return shift + (x - 0.5) * Math.Log(x) - x + 0.5 * Math.Log(2 * Math.PI) + 1 / (12 * x) - 1 / (360 * x * x * x) + 1 / (1260 * Math.Pow(x, 5));
        }
    }
}
