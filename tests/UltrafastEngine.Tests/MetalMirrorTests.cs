// MetalMirrorTests.cs -- the built-in metals Ag, Au, Al (WP P4): complex index from the Rakic 1998 table, reflectance, and the
// polarisation change of a 45 degree mirror against the textbook Fresnel equations.
//
// The catalogue entries hold n + ik tables fetched from refractiveindex.info (Rakic et al., Appl. Opt. 37, 5271). The tests check
// (1) the physics through the whole chain (catalogue -> complex index -> mirror -> output Stokes parameters of circular light) against
// Fresnel formulas written out here independently of the engine, (2) well-known reflectances of the three metals.
using System;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Metal mirrors: Ag, Au, Al from the Rakic table, complex Fresnel reflection, ellipticity of circular light")]
    public class MetalMirrorTests
    {
        private const double C = 299792458.0;

        // textbook amplitude reflection of an absorbing half space N = n + ik from vacuum, exp(-i omega t) convention
        private static void Fresnel(Complex N, double aoiRad, out Complex rs, out Complex rp)
        {
            double ci = Math.Cos(aoiRad), si = Math.Sin(aoiRad);
            Complex root = Complex.Sqrt(N * N - si * si);
            rs = (ci - root) / (ci + root);
            rp = (N * N * ci - root) / (N * N * ci + root);
        }

        private static Complex IndexOf(string name, double lambdaM)
        {
            var m = MaterialLibrary.BuiltIn(name); double w = 2 * Math.PI * C / lambdaM;
            var a = new double[1]; m.Attenuation.Evaluate(new[] { w }, a);
            return new Complex(m.IndexAt(w), a[0] * lambdaM / (4 * Math.PI));
        }

        [Test(Category = "materials", Reference = "Rakic et al., Appl. Opt. 37, 5271 (1998); normal-incidence reflectance R = |(N - 1)/(N + 1)|^2 (Ag > 0.97 (10 um: > 0.98) and Au > 0.95 at 800 nm, Au < 0.55 at 450 nm, Al 0.85-0.92 at 800 nm)", Tolerance = "bounds")]
        public void Metals_ReflectanceAtKnownWavelengths()
        {
            double R(string m, double l) { var n = IndexOf(m, l); var r = (n - 1) / (n + 1); return r.Real * r.Real + r.Imaginary * r.Imaginary; }
            Assert.Greater(R("Ag", 800e-9), 0.97, "Ag 800 nm");
            Assert.Greater(R("Au", 800e-9), 0.95, "Au 800 nm");
            Assert.Less(R("Au", 450e-9), 0.55, "Au absorbs blue");
            Assert.Greater(R("Al", 800e-9), 0.85, "Al 800 nm lower bound");
            Assert.Less(R("Al", 800e-9), 0.92, "Al 800 nm upper bound");
            Assert.Greater(R("Ag", 10e-6), 0.98, "Ag in the mid-infrared");
        }

        [Test(Category = "materials")]
        public void Metals_AreCatalogueEntriesWithVerifiedStatus()
        {
            foreach (var id in new[] { "Ag", "Au", "Al" })
            {
                var e = Catalogue.Get(id, "solid");
                Assert.True(e.Q("index").Status == CatalogueStatus.Verified, id + " status");
                Assert.True(e.Q("index").Source.Contains("Appl. Opt. 37, 5271") && e.Q("index").Source.Contains("refractiveindex.info"), id + " source names the paper and the URL");
            }
            Assert.Equal<string>("Ag", MaterialLibrary.Canonical("silver"), "alias");
        }

        // circular light on a 45 degree mirror: |rs|, |rp| and their phase difference decide the output ellipse
        [Test(Reference = "Fresnel equations for N = n + ik: S1 = (Rs - Rp)/(Rs + Rp), S2 = -2 Im(rs* rp)/(Rs + Rp), |S3| = 2 |Re(rs* rp)|/(Rs + Rp)", Tolerance = "3e-3 (pulse bandwidth)")]
        public void SilverMirror_At45Degrees_EllipticityOfCircularLightMatchesFresnel()
        {
            double lam = 800e-9;
            foreach (var metal in new[] { "Ag", "Au", "Al" })
            {
                var o = O("format", "ultrafast-system", "version", 2, "name", "t");
                o.Set("elements", new JsonArray(new JsonValue[] { O("id", "m", "type", "mirror", "after", metal, "aoiDeg", 45.0) }));
                var r = Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(O("format", "ultrafast-run", "version", 2,
                    "pulse", O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 300e-15, "energyJ", 1e-6, "polarization", "rcp"))));
                var s = PulseMetrics.Summarize(r.Output);

                Fresnel(IndexOf(metal, lam), Math.PI / 4, out var rs, out var rp);
                double Rs = rs.Magnitude * rs.Magnitude, Rp = rp.Magnitude * rp.Magnitude;
                // input (1, i)/sqrt 2 in the (s, p) basis -> output (rs, i rp)/sqrt 2: S1 = Rs - Rp, S2 = -Im(rs* rp) 2, S3 = Re(rs* rp) 2 (over Rs + Rp)
                var rsrp = Complex.Conjugate(rs) * rp;
                double s1 = (Rs - Rp) / (Rs + Rp), s2 = -2 * rsrp.Imaginary / (Rs + Rp), s3 = 2 * Math.Abs(rsrp.Real) / (Rs + Rp);
                // PulseSummary Stokes parameters are normalised to S0
                // the plane of incidence is not along x or y by default, so only the rotation invariants are compared
                Assert.Close(Math.Sqrt(s1 * s1 + s2 * s2), Math.Sqrt(s.S1 * s.S1 + s.S2 * s.S2), 0, 3e-3, metal + " linear part of the Stokes vector");
                Assert.Close(s3, Math.Abs(s.S3), 0, 3e-3, metal + " |S3|/S0");
                // the reflected energy is (Rs + Rp)/2 of the input
                Assert.Close((Rs + Rp) / 2, r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ(), 3e-3, 0, metal + " reflectance");
            }
        }
    }
}
