// LayerRampReferenceTests.cs -- a time-dependent layer rule with a slope and a change already present at the arrival, against the quasi-static
// transfer matrix at the pulse centre (B15-F4), and a coating with a "nonlinear" key (n2 = 0) against the same coating without it (B15-F5).
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Models;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: time-dependent coating layers, ramps and the nonlinear key")]
    public class LayerRampReferenceTests
    {
        private const double Lam = 800e-9, NH = 2.1, NL = 1.46, Arrival = 1e-9, Area = 1e-10;

        private static JsonArray Layers()
        {
            var a = new JsonArray();
            for (int i = 0; i < 13; i++)
                a.Add(i % 2 == 0 ? O("n", NH, "thicknessM", Lam / (4 * NH), "name", "H") : O("n", NL, "thicknessM", Lam / (4 * NL), "name", "L"));
            return a;
        }
        private static JsonObject Free() => O("kind", "stack", "name", "hr", "layers", Layers());
        private static JsonObject WithNl() => O("kind", "stack", "name", "hr", "layers", Layers(), "nonlinear", O("areaM2", Area, "selfSteepening", false));
        private static SystemDescription Mirror(JsonObject c) => Sys(O("id", "pre", "type", "delay", "delayS", Arrival),
            O("id", "M1", "type", "mirror", "before", "Air", "after", "FusedSilica", "aoiDeg", 45.0, "planeOfIncidenceDeg", 0.0, "coating", c));
        private static JsonObject Rule(string e, params object[] p) =>
            O("target", "element:M1", "property", "index", "mode", "add", "model", O("kind", "expression", "expr", e, "params", O(p)), "layer", "H");
        private static RunSpec Run(JsonArray ov) { var x = O("physics", O("nonlinear", false)); if (ov != null) x.Set("overrides", ov); return Spec(Gauss(Lam, 200e-15, 1e-9), x); }
        private static double Diff(RunResult a, RunResult b)
        {
            double pk = a.Output.Ax.Max(z => z.Magnitude), w = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) w = Math.Max(w, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            return w / pk;
        }

        private static Complex Tr(double w, double dnH)
        {
            var a = new JsonArray();
            for (int i = 0; i < 13; i++) a.Add(i % 2 == 0 ? O("n", NH + dnH, "thicknessM", Lam / (4 * NH)) : O("n", NL, "thicknessM", Lam / (4 * NL)));
            var st = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", a), n => MaterialLibrary.BuiltIn(n), "r");
            var e = ThinFilm.Evaluate(w, Math.PI / 4, ThinFilm.ComplexIndex(MaterialLibrary.BuiltIn("Air"), w), ThinFilm.ComplexIndex(MaterialLibrary.BuiltIn("FusedSilica"), w), st.Layers); return e.Rs + e.Rp;
        }

        // A change dn present at the arrival is taken exactly through the transfer matrix of the changed stack, with the carrier phase and the group delay
        // XX, so the stored envelopes differ by exactly exp(i [d phi(w0) + d tau (w - w0)]), d phi and d tau those of r_changed / r_plain
        // (an overall phase and delay: the true fields are equal). The magnitudes are equal.
        [Test(Reference = "Transfer matrix (Abeles) r(n + dn) / r(n): the stored envelopes of the time-dependent rule and of the static rule differ by the carrier phase and the group delay of the change", Tolerance = "magnitude 1e-9; phase 1e-3 of the change's phase")]
        public void ChangePresentAtTheArrival_DiffersFromTheStaticRule_ByTheFrameCarrierPhaseAndDelayOnly()
        {
            const double dn = 1e-4;
            var plain = Go(Mirror(Free()), Run(null));
            var stat = Go(Mirror(Free()), Run(A(Rule("dn", "dn", dn))));
            var step = Go(Mirror(Free()), Run(A(Rule("step(t_lab - 5e-10)*dn", "dn", dn))));
            var g = plain.Output.Grid; double w0 = g.ReportOmega;
            double h = 1e-4 * w0;
            Func<double, double> dphi = w => (Tr(w, dn) / Tr(w, 0)).Phase;
            double wl = g.OmegaCenter, phi0 = dphi(wl), tau = (dphi(w0 + h) - dphi(w0 - h)) / (2 * h);   // phase at the lattice centre, delay at the pulse carrier
            Assert.Greater(Math.Abs(phi0), 1e-4, "a measurable phase");
            double sm = plain.Output.Ax.Max(z => z.Magnitude), worstMag = 0, worstPh = 0; int count = 0;
            for (int k = 0; k < g.N; k++)
            {
                if (plain.Output.Ax[k].Magnitude < 1e-3 * sm) continue;
                var q = step.Output.Ax[k] / stat.Output.Ax[k];
                worstMag = Math.Max(worstMag, Math.Abs(q.Magnitude - 1));
                worstPh = Math.Max(worstPh, Math.Abs(q.Phase - (phi0 + tau * (g.OmegaAbsolute[k] - wl))));
                count++;
            }
            Assert.Greater(count, 50, "bins");
            Assert.Less(worstMag, 1e-9, "|step / static| - 1");
            Assert.Less(worstPh, 1e-3 * Math.Abs(phi0), "phase of step / static against d phi(w0) + d tau (w - w0): " + worstPh.ToString("G3") + " of " + phi0.ToString("G3"));
        }

        // A coating with a "nonlinear" key (n2 = 0, no carriers) is a nonlinear run for the grid planner (room for new frequencies: a margin of at
        // least 3 and a span of 0.1 of the carrier), so its grid is finer than that of the same coating without the key. On the same grid the two are
        // the same field bit for bit: the time-dependent rule acts identically.
        [Test(Reference = "Identity: n2 = 0 adds nothing; on a fixed grid the coating with a nonlinear key and the coating without give the same field", Tolerance = "0 (bit for bit); planner: finer time step with the key")]
        public void NonlinearKeyWithZeroN2_PlusATimeDependentRule_IsTheSameFieldOnTheSameGrid()
        {
            var plain = Go(Mirror(Free()), Run(null));
            var gr = plain.Output.Grid; double win = gr.N * gr.DTime;
            const string e = "1e-9*t/1e-12";
            var auto0 = Go(Mirror(Free()), Run(A(Rule(e)))); var auto1 = Go(Mirror(WithNl()), Run(A(Rule(e))));
            Assert.Less(auto1.Output.Grid.DTime, 0.9 * auto0.Output.Grid.DTime, "the nonlinear key makes the planner leave room for new frequencies");
            RunSpec Fixed() { var x = O("physics", O("nonlinear", false), "grid", O("auto", false, "n", gr.N, "windowS", win)); x.Set("overrides", A(Rule(e))); return Spec(Gauss(Lam, 200e-15, 1e-9), x); }
            var fa = Go(Mirror(Free()), Fixed()); var fb = Go(Mirror(WithNl()), Fixed());
            Assert.Equal(fa.Output.Grid.DTime, fb.Output.Grid.DTime, "same grid");
            Assert.Greater(Diff(plain, fa), 1e-10, "the rule acts");
            Assert.Equal(0.0, Diff(fa, fb), "difference");
        }
    }
}
