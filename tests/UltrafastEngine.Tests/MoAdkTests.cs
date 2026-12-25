// MoAdkTests.cs -- molecular tunnel ionisation (Physics/TunnelRates.cs, MoAdkRate). References: Kjeldsen and Madsen, J. Phys. B 37, 2033
// (2004), eq. 17-20 (quoting Tong, Zhao and Lin, Phys. Rev. A 66, 033402 (2002)); coefficients of Zhao et al., Phys. Rev. A 81, 033423
// (2010), Tables II and III; the hydrogen tunnelling limit of Landau and Lifshitz; Wigner's rotation matrix in Sakurai's convention.
using System;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class MoAdkTests
    {
        private const double HartreeEv = 4.3597447222071e-18 / 1.602176634e-19, AuField = 5.14220674763e11, AuTime = 2.4188843265857e-17;

        private static MoAdkCoefficient C(int l, int m, double c) => new MoAdkCoefficient(l, m, c);

        [Test(Reference = "hydrogen 1s: psi = 2 e^-r Y00, W = (4/F) e^(-2/(3F)) (Landau & Lifshitz QM sect. 77)", Tolerance = "1e-12")]
        public void HydrogenAtomLimit()
        {
            var h = new MoAdkRate(0.5 * HartreeEv, new[] { C(0, 0, 2) }, 0);
            foreach (double f in new[] { 0.03, 0.05, 0.08 })
                Assert.Close(4 / f * Math.Exp(-2 / (3 * f)) / AuTime, h.StaticRate(f * AuField), 1e-12, 0, "static rate at F = " + f);
        }

        [Test(Reference = "with C_l0^2 = C^2_{n*l*} kappa^(2n*+1) and theta = 0, eq. 18 is the atomic ADK rate of the engine (m = 0)", Tolerance = "1e-12")]
        public void SingleL_EqualsTheEngineAdk()
        {
            double ip = 15.760, ipAu = ip * 1.602176634e-19 / 4.3597447222071e-18, kappa = Math.Sqrt(2 * ipAu), ns = 1 / kappa;
            double c2 = Math.Exp(2 * ns * Math.Log(2) - Math.Log(ns) - IonizationMath.LogGamma(2 * ns) - IonizationMath.LogGamma(1));
            foreach (int l in new[] { 0, 1 })
            {
                var mo = new MoAdkRate(ip, new[] { C(l, 0, Math.Sqrt(c2 * Math.Pow(kappa, 2 * ns + 1))) }, 0);
                var adk = new AdkRate(ip, 1, l);
                foreach (double f in new[] { 0.02, 0.05 })
                    Assert.Close(adk.StaticRate(f * AuField), mo.StaticRate(f * AuField), 1e-12, 0, "l = " + l + ", F = " + f);
            }
        }

        [Test(Reference = "Wigner d matrices are unitary; d^1_00 = cos t, d^2_00 = (3 cos^2 t - 1)/2, d^1_10 = -sin t / sqrt 2 (Sakurai)", Tolerance = "1e-12")]
        public void WignerD_IsUnitaryAndMatchesClosedForms()
        {
            foreach (double t in new[] { 0.0, 0.3, 1.1, Math.PI / 2, 2.7 })
            {
                for (int l = 0; l <= 6; l++)
                    for (int m = -l; m <= l; m++)
                    {
                        double s = 0;
                        for (int mp = -l; mp <= l; mp++) { double d = MoAdkRate.Wigner(l, mp, m, t); s += d * d; }
                        Assert.Close(1, s, 1e-12, 0, $"sum over m' of d^2, l = {l}, m = {m}, theta = {t}");
                    }
                Assert.Close(Math.Cos(t), MoAdkRate.Wigner(1, 0, 0, t), 0, 1e-12, "d^1_00");
                Assert.Close((3 * Math.Cos(t) * Math.Cos(t) - 1) / 2, MoAdkRate.Wigner(2, 0, 0, t), 0, 1e-12, "d^2_00");
                Assert.Close(-Math.Sin(t) / Math.Sqrt(2), MoAdkRate.Wigner(1, 1, 0, t), 0, 1e-12, "d^1_10");
            }
        }

        [Test(Reference = "symmetry: a pi orbital (m = 1) has B(0) = sum_l sqrt((2l+1)/2) C_l d^l_01(theta) = 0 at theta = 0 and pi/2 for even l", Tolerance = "1e-15 absolute")]
        public void PiOrbital_HasNoM0TermAlongOrAcrossTheAxis()
        {
            foreach (double t in new[] { 0.0, Math.PI / 2 })
            {
                double b0 = Math.Sqrt(5.0 / 2) * 0.52 * MoAdkRate.Wigner(2, 0, 1, t) + Math.Sqrt(9.0 / 2) * 0.03 * MoAdkRate.Wigner(4, 0, 1, t);
                Assert.Close(0, b0, 0, 1e-15, "B(0) at theta = " + t);
            }
        }

        [Test(Reference = "Kjeldsen & Madsen eq. 20: cycle average sqrt(3F/(pi kappa^3)) times the static rate; a spherical orbital has no orientation", Tolerance = "1e-12")]
        public void CycleAverageAndRandomAlignment()
        {
            var fixedAngle = new MoAdkRate(15.58, new[] { C(0, 0, 2.68) }, 0);
            var random = new MoAdkRate(15.58, new[] { C(0, 0, 2.68) });
            double kappa3 = Math.Pow(2 * 15.58 * 1.602176634e-19 / 4.3597447222071e-18, 1.5);
            double f = 0.05, e = f * AuField, I = 0.5 * 299792458.0 * 8.8541878128e-12 * e * e;
            Assert.Close(Math.Sqrt(3 * f / (Math.PI * kappa3)) * fixedAngle.StaticRate(e), fixedAngle.Rate(I), 1e-12, 0, "cycle average");
            foreach (double t in new[] { 25.0, 77.0, 90.0 })
                Assert.Close(new MoAdkRate(15.58, new[] { C(0, 0, 2.68) }, t).StaticRate(e), random.StaticRate(e), 1e-12, 0, "random alignment = any angle, l = 0, theta " + t);
        }

        [Test(Reference = "Zhao et al., Phys. Rev. A 81, 033423 (2010), Tables II (vertical Ip) and III (C_lm; the Tong, Zhao and Lin 2002 values quoted under each)", Tolerance = "exact")]
        public void Catalogue_CoefficientsAreThePublishedTable()
        {
            void Check(string sp, double ip, MoAdkCoefficient[] set, int m, params (int L, double C)[] want)
            {
                Assert.Close(ip, GasData.Get(sp).MoAdkIonizationEv, 0, 0, sp + " Ip");
                Assert.Equal(want.Length, set.Length, sp + " terms");
                for (int i = 0; i < want.Length; i++) { Assert.Equal(want[i].L, set[i].L, sp + " l"); Assert.Equal(m, set[i].M, sp + " m"); Assert.Close(want[i].C, set[i].C, 0, 0, sp + " C"); }
            }
            Check("N2", 15.58, GasData.Get("N2").MoAdkZhao2010, 0, (0, 2.68), (2, 1.10), (4, 0.06));
            Check("N2", 15.58, GasData.Get("N2").MoAdkTong2002, 0, (0, 2.02), (2, 0.78), (4, 0.04));
            Check("O2", 12.03, GasData.Get("O2").MoAdkZhao2010, 1, (2, 0.52), (4, 0.03));
            Check("O2", 12.03, GasData.Get("O2").MoAdkTong2002, 1, (2, 0.62), (4, 0.03));
            Check("CO2", 13.78, GasData.Get("CO2").MoAdkZhao2010, 1, (2, 1.97), (4, 0.40), (6, 0.04));
            Assert.True(GasData.Get("CO2").MoAdkTong2002 == null, "the table gives no Tong 2002 values for CO2");
        }

        [Test(Reference = "eq. 18-19 evaluated independently with all m' for N2 at theta = 0 and pi/2; the m' = 0 part alone is (B(0, 0) / B(0, pi/2))^2", Tolerance = "1e-12")]
        public void N2_AlongAxisOverAcross_IsTheM0CoefficientRatio()
        {
            var terms = new[] { (L: 0, C: 2.68), (L: 2, C: 1.10), (L: 4, C: 0.06) };
            double ipAu = 15.58 * 1.602176634e-19 / 4.3597447222071e-18, kappa = Math.Sqrt(2 * ipAu), F = 0.05;
            double Fact(int n) => n < 2 ? 1 : n * Fact(n - 1);
            double B(int mp, double t)
            {
                int am = Math.Abs(mp);
                return terms.Where(x => x.L >= am).Sum(x => ((am + mp) / 2 % 2 == 0 ? 1 : -1) * Math.Sqrt((2 * x.L + 1) * Fact(x.L + am) / (2 * Fact(x.L - am))) * x.C * MoAdkRate.Wigner(x.L, mp, 0, t));
            }
            double W(double t) => Enumerable.Range(-4, 9).Sum(mp => B(mp, t) * B(mp, t) / (Math.Pow(2, Math.Abs(mp)) * Fact(Math.Abs(mp))) * Math.Pow(2 * kappa * kappa * kappa / F, 2 / kappa - Math.Abs(mp) - 1));
            var along = new MoAdkRate(15.58, GasData.Get("N2").MoAdkZhao2010, 0);
            var across = new MoAdkRate(15.58, GasData.Get("N2").MoAdkZhao2010, 90);
            double want = W(0) / W(Math.PI / 2), got = along.StaticRate(F * AuField) / across.StaticRate(F * AuField);
            double m0 = Math.Pow(B(0, 0) / B(0, Math.PI / 2), 2);
            Console.WriteLine($"    W(0) / W(90 deg) = {got:G6}; the m' = 0 part alone {m0:G6}");
            Assert.Close(want, got, 1e-12, 0, "ratio along over across");
            Assert.Close(Math.Pow(3.7616 / 1.0731, 2), m0, 1e-3, 0, "m' = 0 part from B(0) = sum sqrt((2l+1)/2) C_l P_l");
        }

        private static RunResult Cell(Serialization.JsonObject ion, bool carrier, double energy, double lambda = 800e-9, string gas = "N2")
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", O("gas", O("species", gas, "pressureBar", 1.0), "n2", 0.0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "gas", "lengthM", 2e-6, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion)));
            var run = O("format", "ultrafast-run", "version", 2, "physics", carrier ? O("selfSteepening", false, "fieldMode", "carrier", "fieldHarmonic", 24) : O("selfSteepening", false));
            run.Set("pulse", Gauss(lambda, 30e-15, energy));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        [Test(Reference = "the run takes the MO-ADK rate: density = n int W(I(t)) dt of the input pulse; the tunnel-regime warning above gamma = 0.5", Tolerance = "1 %")]
        public void Run_UsesTheMolecularRate_AndWarnsOutsideTheTunnelRegime()
        {
            double area = 1e-7, E = 3e-3;
            var r = Cell(O("model", "moadk", "skipNegligible", false), false, E);
            var rate = new MoAdkRate(15.58, GasData.Get("N2").MoAdkZhao2010);
            double dt = r.Input.Grid.DTime, s = 0;
            foreach (var p in PulseMetrics.TemporalPower(r.Input)) s += rate.Rate(p / area) * dt;
            double rhoN = 1e5 / (1.380649e-23 * 293.15);
            Assert.Close(rhoN * (1 - Math.Exp(-s)), r.Records[0].Values["peakElectronDensityM3"], 0.01, 0, "density");
            Assert.True(r.Warnings.Any(w => w.Contains("MO-ADK is a tunnel rate")), "gamma above 0.5 at 800 nm and this intensity: warned");
            Assert.True(r.Records[0].Notes.All(n => !n.Contains("skipped")), "kept");
            var carrier = Cell(O("model", "moadk", "skipNegligible", false, "alignment", 0.0), true, E);
            Assert.Greater(carrier.Records[0].Values["peakElectronDensityM3"], 0, "carrier-resolved run");
        }
    }
}
