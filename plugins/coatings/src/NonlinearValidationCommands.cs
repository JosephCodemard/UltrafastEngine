// NonlinearValidationCommands.cs -- the JSON face of the nonlinear validation levels (work package K9).
//
//   coatings.nonlinear_tmm      Level 2 {stack, wavelengthM, aoiDeg, pol, n2M2PerW, carriers, pulse, grid, slicesPerWavelength = 64, selfConsistent = true,
//                               nondispersive = false} -> reflected envelope, B, centroid shift, carriers, quasiStaticRatio; the Level 1 numbers next to it
//   coatings.fdtd               Level 3 {as above, any angle and polarisation, pointsPerWavelength = 96, kerr = true, includeCarriers = true, linearCheck = false} -> the same read-outs,
//                               the energy balance, and with linearCheck r(omega) of the FDTD against the transfer matrix
//   coatings.nonlinear_compare  Levels 1, 1.5, 2 and 3 on one request (materials at their carrier index) -> B, centroid shift and density per level, the ratios,
//                               run times (Level 1.5: the carriers of the time-resolved internal field, the default of the fitting plugin's coating operator)
// Every reply has levelOneChi = max |GD| over the band / tau_TL, bandwidthRatio and the limits (core CoatingTimeScale), and a warning when the "level1" numbers
// are outside their measured range (WP B3, B3b).
// Request keys: see NonlinearProblem.FromJson. Docs: docs/plugins/coatings.md#validation-levels-2-and-3.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public static class NonlinearValidationCommands
    {
        public static readonly string[] Names = { "coatings.nonlinear_tmm", "coatings.fdtd", "coatings.nonlinear_compare" };

        public static JsonObject Run(string name, JsonObject req)
        {
            switch (name)
            {
                case "coatings.nonlinear_tmm": return Tmm(req);
                case "coatings.fdtd": return Fdtd(req);
                case "coatings.nonlinear_compare": return Compare(req);
                default: throw new JsonException("unknown coatings command " + name);
            }
        }

        private static double[] Intensity(Complex[] a) => a.Select(z => z.Magnitude * z.Magnitude).ToArray();

        private static JsonObject Level(NonlinearProblem pr, NonlinearOutput o, bool arrays)
        {
            var j = new JsonObject();
            foreach (var kv in o.Values) j.Set(kv.Key, kv.Value);
            j.Set("seconds", o.Seconds);
            if (o.ReflectedP != null)
            {
                JsonObject Component(Complex[] nl, Complex[] lin)
                {
                    double ein = pr.Incident.Sum(z => z.Magnitude * z.Magnitude);
                    var c = new JsonObject().Set("bRad", NonlinearProblem.BAtPeak(nl, lin)).Set("reflectedFraction", nl.Sum(z => z.Magnitude * z.Magnitude) / ein);
                    if (arrays) c.Set("reflectedIntensityWM2", JsonValue.FromArray(Intensity(nl))).Set("nonlinearPhaseRad", JsonValue.FromArray(NonlinearProblem.PhaseCurve(nl, lin)));
                    return c;
                }
                j.Set("s", Component(o.Reflected, o.Reference)).Set("p", Component(o.ReflectedP, o.ReferenceP));
                if (arrays) j.Set("reflectedIntensityWM2", JsonValue.FromArray(o.Reflected.Select((z, i) => z.Magnitude * z.Magnitude + o.ReflectedP[i].Magnitude * o.ReflectedP[i].Magnitude)));
            }
            else if (arrays)
            {
                j.Set("reflectedIntensityWM2", JsonValue.FromArray(Intensity(o.Reflected)));
                j.Set("nonlinearPhaseRad", JsonValue.FromArray(NonlinearProblem.PhaseCurve(o.Reflected, o.Reference ?? pr.LinearOutput)));
            }
            return j;
        }

        private static JsonObject Common(NonlinearProblem pr)
        {
            var v = pr.ValidityNumbers();
            return new JsonObject().Set("timeFs", JsonValue.FromArray(pr.Grid.T.Select(t => t * 1e15)))
                .Set("incidentIntensityWM2", JsonValue.FromArray(Intensity(pr.Incident)))
                .Set("linearIntensityWM2", JsonValue.FromArray(Intensity(pr.LinearOutput)))
                .Set("peakIntensityWM2", pr.PeakIntensityWM2).Set("durationFwhmFs", pr.DurationFwhmS * 1e15)
                .Set("groupDelayFs", pr.GroupDelayS(pr.OmegaC) * 1e15)
                .Set("levelOneChi", v.chi).Set("bandGroupDelayFs", v.gdBandS * 1e15).Set("bandwidthRatio", v.x)
                .Set("kerrChiLimit", CoatingTimeScale.KerrChiLimit).Set("levelOneChiLimit", CoatingTimeScale.LevelOneChiLimit).Set("levelOneBandwidthLimit", CoatingTimeScale.LevelOneBandwidthLimit);
        }

        /// <summary>The validity warning of the "level1" numbers in the reply (Kerr B and the carriers of the carrier standing wave; core
        /// <see cref="CoatingTimeScale"/>), added to the request's warnings.</summary>
        private static void StackTime(NonlinearProblem pr, string command)
        {
            var v = pr.ValidityNumbers();
            var w = CoatingTimeScale.Warning(command + " (Level 1)", v.chi, v.gdBandS, v.tauTlS, v.x, pr.N2.Any(x => x != 0), pr.Carriers != null ? "level1" : null);
            if (w != null) pr.Warnings.Add(w);
        }

        private static JsonObject Tail(JsonObject o, NonlinearProblem pr)
        {
            o.Set("notes", new JsonArray(pr.Notes.Select(s => (JsonValue)s).ToArray()));
            o.Set("warnings", new JsonArray(pr.Warnings.Select(s => (JsonValue)s).ToArray()));
            return o;
        }

        private const string NoChi2 = "Level 2 is an envelope model at the fundamental; the coating's chi2 is in Level 1 (coating.nonlinear.chi2) and Level 3 (coatings.fdtd)";

        public static JsonObject Tmm(JsonObject req)
        {
            if (req.Has("chi2")) throw new JsonException(NoChi2);
            var pr = NonlinearProblem.FromJson(req, req.GetBool("nondispersive", false));
            var l2 = QuasiStaticTmm.Run(pr, req.GetInt("slicesPerWavelength", 64), req.GetBool("selfConsistent", true));
            var l1 = pr.Populations == null && pr.LevelTwoOnly == null ? pr.Level1() : null;
            var o = Common(pr);
            foreach (var kv in Level(pr, l2, true)) o.Set(kv.Key, kv.Value);
            if (l1 != null) o.Set("level1", Level(pr, l1, false));
            else if (pr.Populations != null) pr.Notes.Add("level1 is not reported: a population in a layer needs the time-resolved field (Level 1.5 and above)");
            else pr.Notes.Add("level1 is not reported: this command's Level 1 has n2 and multiphoton carriers for one polarisation, the request also has " + pr.LevelTwoOnly + " (the engine's coating models the film laws at Levels 1 and 1.5)");
            if (l1 != null && pr.Carriers != null && (pr.Carriers.Avalanche || !double.IsInfinity(pr.Carriers.RecombinationS)))
                pr.Notes.Add("the level1 numbers have no avalanche, recombination or depletion");
            StackTime(pr, "coatings.nonlinear_tmm");
            return Tail(o, pr);
        }

        /// <summary>The vector lattice (Fdtd1DVector) at an angle, for p light and for two polarisations; else the one-component lattice.</summary>
        private static bool Vector(NonlinearProblem pr) => Math.Abs(pr.ThetaRad) > 1e-12 || pr.IsP || pr.TwoPolarisations || pr.LayerFits != null || pr.Chi2 != null
            || pr.Multiphoton != null || (pr.N4 != null && pr.N4.Any(x => x != 0)) || (pr.RamanFraction != null && pr.RamanFraction.Any(x => x != 0));

        /// <summary>What the Level 1 and 1.5 of this plugin do not model in this request (so the levels cannot be compared), or null.</summary>
        private static string NotAtEveryLevel(NonlinearProblem pr)
        {
            string only = pr.FilmLawsOnly;
            if (pr.Carriers != null && (pr.Carriers.Avalanche || !double.IsInfinity(pr.Carriers.RecombinationS))) only = (only == null ? "" : only + ", ") + "avalanche or recombination";
            return only;
        }

        private static JsonObject SecondHarmonic(NonlinearOutput o)
        {
            JsonObject Part(Complex[] s, Complex[] p) => new JsonObject().Set("sIntensityWM2", JsonValue.FromArray(Intensity(s))).Set("pIntensityWM2", JsonValue.FromArray(Intensity(p)));
            return new JsonObject().Set("reflected", Part(o.ShReflectedS, o.ShReflectedP)).Set("transmitted", Part(o.ShTransmittedS, o.ShTransmittedP));
        }

        private static NonlinearOutput LevelThree(NonlinearProblem pr, bool kerr, bool carriers) => Vector(pr) ? Fdtd1DVector.Run(pr, kerr, carriers) : Fdtd1D.Run(pr, kerr, carriers);

        public static JsonObject Fdtd(JsonObject req)
        {
            var pr = NonlinearProblem.FromJson(req, true);
            var o = Common(pr);
            if (req.GetBool("linearCheck", false))
            {
                var (w, rf, rt, err, _) = Vector(pr) ? Fdtd1DVector.LinearCheck(pr) : Fdtd1D.LinearCheck(pr);
                o.Set("linearCheck", new JsonObject().Set("wavelengthsM", JsonValue.FromArray(w.Select(x => 2 * Math.PI * NonlinearProblem.C / x)))
                    .Set("rFdtdRe", JsonValue.FromArray(rf.Select(z => z.Real))).Set("rFdtdIm", JsonValue.FromArray(rf.Select(z => z.Imaginary)))
                    .Set("rTmmRe", JsonValue.FromArray(rt.Select(z => z.Real))).Set("rTmmIm", JsonValue.FromArray(rt.Select(z => z.Imaginary)))
                    .Set("maxAbsError", err));
            }
            var l3 = LevelThree(pr, req.GetBool("kerr", true), req.GetBool("includeCarriers", true));
            foreach (var kv in Level(pr, l3, true)) o.Set(kv.Key, kv.Value);
            if (l3.ShReflectedS != null) o.Set("secondHarmonic", SecondHarmonic(l3));
            if (pr.Populations != null) pr.Notes.Add("level1 is not reported: a population in a layer needs the time-resolved field (Level 1.5 and above)");
            else if (pr.TwoPolarisations) pr.Notes.Add("level1 is not reported: this command's Level 1 takes one polarisation");
            else if (pr.FilmLawsOnly != null) pr.Notes.Add("level1 is not reported: this command's Level 1 has n2 and multiphoton carriers only, the request also has " + pr.FilmLawsOnly);
            else o.Set("level1", Level(pr, pr.Level1(), false));
            StackTime(pr, "coatings.fdtd");
            return Tail(o, pr);
        }

        public static JsonObject Compare(JsonObject req)
        {
            if (req.Has("chi2")) throw new JsonException(NoChi2);
            var pr = NonlinearProblem.FromJson(req, true);
            string only = NotAtEveryLevel(pr);
            if (pr.TwoPolarisations) only = (only == null ? "" : only + ", ") + "two polarisations";
            if (only != null) throw new JsonException("coatings.nonlinear_compare compares Levels 1 to 3 on what all of them model (n2 and multiphoton carriers, one polarisation); the request has " + only + ": use coatings.nonlinear_tmm");
            var l1 = pr.Populations == null ? pr.Level1() : null;
            var l2 = QuasiStaticTmm.Run(pr, req.GetInt("slicesPerWavelength", 64), req.GetBool("selfConsistent", true));
            var l3 = LevelThree(pr, true, true);
            var l15 = pr.Level15();
            var o = Common(pr);
            if (l1 != null) o.Set("level1", Level(pr, l1, true));
            else pr.Notes.Add("level1 is not reported: a population in a layer needs the time-resolved field (Level 1.5 and above)");
            o.Set("level15", Level(pr, l15, true)).Set("level2", Level(pr, l2, true)).Set("level3", Level(pr, l3, true));
            double b3 = l3.Values["bRad"];
            var bo = new JsonObject();
            if (l1 != null) bo.Set("level1Reported", l1.Values["bReportedRad"]).Set("level1", l1.Values["bRad"]);
            o.Set("bRad", bo.Set("level2", l2.Values["bRad"]).Set("level3", b3));
            if (l1 != null) o.Set("level1OverLevel3", l1.Values["bRad"] / b3);
            o.Set("level2OverLevel3", l2.Values["bRad"] / b3);
            if (pr.Carriers != null && l1 != null)
            {
                double s3 = l3.Values["centroidShiftRadPerS"], d3 = l3.Values["meanCarrierDensityM3"];
                o.Set("centroidShiftRadPerS", new JsonObject().Set("level1", l1.Values["centroidShiftRadPerS"]).Set("level15", l15.Values["centroidShiftRadPerS"]).Set("level2", l2.Values["centroidShiftRadPerS"]).Set("level3", s3));
                o.Set("meanCarrierDensityM3", new JsonObject().Set("level1", l1.Values["meanCarrierDensityM3"]).Set("level15", l15.Values["meanCarrierDensityM3"]).Set("level3", d3));
            }
            o.Set("quasiStaticRatio", l2.Values["quasiStaticRatio"]);
            StackTime(pr, "coatings.nonlinear_compare");
            return Tail(o, pr);
        }
    }
}
