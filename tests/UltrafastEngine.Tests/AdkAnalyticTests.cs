// AdkAnalyticTests: the ADK rate of the engine against the exact tunnelling limit of hydrogen 1s and against Luna.jl's regression numbers for helium.
// Classes: AdkAnalyticTests.
// Hydrogen 1s (Z = 1, l = 0, Ip = 0.5 Eh, kappa = 1, n* = 1): the ADK coefficient C^2 = 2^(2n*) / (n* Gamma(n*+l*+1) Gamma(n*-l*)) with l* = n* - 1 = 0 is 4, and the
// static rate W = C^2 Ip (2 kappa^3 / F)^(2n*-1) exp(-2 kappa^3 / (3F)) reduces to W = (4 / F) exp(-2 / (3F)) in atomic units (Landau & Lifshitz, Quantum Mechanics,
// section 77, problem 2: the leading term of the exact static ionisation rate of hydrogen in a weak field F; the exact rate has relative corrections of order F, about
// 2-5 % at F = 0.02-0.05, which are NOT part of the ADK formula and are not gated here). The cycle-averaged rate is the static rate times sqrt(3 F / (pi kappa^3)).
// Helium: Luna.jl test/test_ionisation.jl (fetched 2026-12-21, https://github.com/LupoLab/Luna.jl) asserts ionrate_ADK(:He, 1e10) = 2 * 1.2416371415312408e-18 and
// ionrate_ADK(:He, 2e10) = 2 * 1.0772390893742478 (per second, static, field in V/m). Luna.jl src/Ionisation.jl (same date) builds the rate with occupancy 2 and
// C^2 = 2^(2n*) / (n* Gamma(n*+1) Gamma(n*)), i.e. l* = 0 in the Gamma functions where the engine (and Ammosov-Delone-Krainov, l* = n* - 1) uses Gamma(2n*) Gamma(1).
// The Luna / engine ratio of 1.558 and 1.562 equals (occupancy 2) x (C^2 ratio 0.7825) = 1.565 within 0.5 %: a convention difference, not an error of the engine's hydrogen limit.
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

        [Test(Reference = "Luna.jl test/test_ionisation.jl: ionrate_ADK(:He, 1e10 V/m) = 2*1.2416371415312408e-18 /s, ionrate_ADK(:He, 2e10 V/m) = 2*1.0772390893742478 /s (fetched 2026-12-21)", Tolerance = "1 % after the two convention factors (occupancy 2, C^2 with l* = 0)")]
        public void Adk_Helium_DiffersFromLunaByTheStatedConventionsOnly()
        {
            double ip = 24.587387, kappa = Math.Sqrt(2 * ip / HartreeEv), ns = 1 / kappa;
            // C^2 of Luna (Gamma(n*+1) Gamma(n*)) over C^2 of the engine (Gamma(2n*) Gamma(1))
            double c2Ratio = Math.Exp(Gamma(2 * ns) - Gamma(ns + 1) - Gamma(ns));
            var adk = new AdkRate(ip, 1, 0);
            foreach (var (field, luna) in new[] { (1e10, 2 * 1.2416371415312408e-18), (2e10, 2 * 1.0772390893742478) })
            {
                double engine = adk.StaticRate(field);
                Console.WriteLine($"    E = {field:E1} V/m: engine {engine:E6}, Luna {luna:E6}, ratio {luna / engine:F4}; occupancy 2 x C^2 ratio {2 * c2Ratio:F4}");
                Assert.Close(2 * c2Ratio, luna / engine, 0.01, 0, "Luna / engine = occupancy x C^2 ratio at " + field);
                Assert.True(luna / engine > 1.5 && luna / engine < 1.6, "the finding: Luna is 1.56 above the engine");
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
