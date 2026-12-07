// NonlinearValidationCommands.cs -- the JSON face of the nonlinear validation levels (work package K9).
//
//   coatings.nonlinear_tmm      Level 2 {stack, wavelengthM, aoiDeg, pol, n2M2PerW, carriers, pulse, grid, slicesPerWavelength = 64, selfConsistent = true,
//                               nondispersive = false} -> reflected envelope, B, centroid shift, carriers, quasiStaticRatio; the Level 1 numbers next to it
//   coatings.fdtd               Level 3 {as above at aoiDeg 0, pointsPerWavelength = 96, kerr = true, includeCarriers = true, linearCheck = false} -> the same read-outs,
//                               the energy balance, and with linearCheck r(omega) of the FDTD against the transfer matrix
//   coatings.nonlinear_compare  Levels 1, 2 and 3 on one request (materials at their carrier index) -> B and centroid shift per level, the ratios, run times
// Every reply has levelOneChi = |GD(omega_c)| / tau_TL and levelOneChiLimit (core CoatingTimeScale), and a warning when chi is above the limit (WP B3).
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
            if (arrays)
            {
                j.Set("reflectedIntensityWM2", JsonValue.FromArray(Intensity(o.Reflected)));
                j.Set("nonlinearPhaseRad", JsonValue.FromArray(NonlinearProblem.PhaseCurve(o.Reflected, o.Reference ?? pr.LinearOutput)));
            }
            return j;
        }

        private static JsonObject Common(NonlinearProblem pr)
        {
            return new JsonObject().Set("timeFs", JsonValue.FromArray(pr.Grid.T.Select(t => t * 1e15)))
                .Set("incidentIntensityWM2", JsonValue.FromArray(Intensity(pr.Incident)))
                .Set("linearIntensityWM2", JsonValue.FromArray(Intensity(pr.LinearOutput)))
                .Set("peakIntensityWM2", pr.PeakIntensityWM2).Set("durationFwhmFs", pr.DurationFwhmS * 1e15)
                .Set("groupDelayFs", pr.GroupDelayS(pr.OmegaC) * 1e15)
                .Set("levelOneChi", CoatingTimeScale.Chi(pr.GroupDelayS(pr.OmegaC), pr.DurationFwhmS)).Set("levelOneChiLimit", CoatingTimeScale.LevelOneChiLimit);
        }

        /// <summary>The Level 1 validity warning (chi = |GD(omega_c)| / tau_TL above the limit), added to the request's warnings.</summary>
        private static void StackTime(NonlinearProblem pr, string command)
        {
            var w = CoatingTimeScale.LevelOneWarning(command + " (Level 1)", pr.GroupDelayS(pr.OmegaC), pr.DurationFwhmS);
            if (w != null) pr.Warnings.Add(w);
        }

        private static JsonObject Tail(JsonObject o, NonlinearProblem pr)
        {
            o.Set("notes", new JsonArray(pr.Notes.Select(s => (JsonValue)s).ToArray()));
            o.Set("warnings", new JsonArray(pr.Warnings.Select(s => (JsonValue)s).ToArray()));
            return o;
        }

        public static JsonObject Tmm(JsonObject req)
        {
            var pr = NonlinearProblem.FromJson(req, req.GetBool("nondispersive", false));
            var l2 = QuasiStaticTmm.Run(pr, req.GetInt("slicesPerWavelength", 64), req.GetBool("selfConsistent", true));
            var l1 = pr.Level1();
            var o = Common(pr);
            foreach (var kv in Level(pr, l2, true)) o.Set(kv.Key, kv.Value);
            o.Set("level1", Level(pr, l1, false));
            StackTime(pr, "coatings.nonlinear_tmm");
            return Tail(o, pr);
        }

        public static JsonObject Fdtd(JsonObject req)
        {
            var pr = NonlinearProblem.FromJson(req, true);
            var o = Common(pr);
            if (req.GetBool("linearCheck", false))
            {
                var (w, rf, rt, err, _) = Fdtd1D.LinearCheck(pr);
                o.Set("linearCheck", new JsonObject().Set("wavelengthsM", JsonValue.FromArray(w.Select(x => 2 * Math.PI * NonlinearProblem.C / x)))
                    .Set("rFdtdRe", JsonValue.FromArray(rf.Select(z => z.Real))).Set("rFdtdIm", JsonValue.FromArray(rf.Select(z => z.Imaginary)))
                    .Set("rTmmRe", JsonValue.FromArray(rt.Select(z => z.Real))).Set("rTmmIm", JsonValue.FromArray(rt.Select(z => z.Imaginary)))
                    .Set("maxAbsError", err));
            }
            var l3 = Fdtd1D.Run(pr, req.GetBool("kerr", true), req.GetBool("includeCarriers", true));
            foreach (var kv in Level(pr, l3, true)) o.Set(kv.Key, kv.Value);
            o.Set("level1", Level(pr, pr.Level1(), false));
            StackTime(pr, "coatings.fdtd");
            return Tail(o, pr);
        }

        public static JsonObject Compare(JsonObject req)
        {
            var pr = NonlinearProblem.FromJson(req, true);
            var l1 = pr.Level1();
            var l2 = QuasiStaticTmm.Run(pr, req.GetInt("slicesPerWavelength", 64), req.GetBool("selfConsistent", true));
            var l3 = Fdtd1D.Run(pr);
            var o = Common(pr);
            o.Set("level1", Level(pr, l1, true)).Set("level2", Level(pr, l2, true)).Set("level3", Level(pr, l3, true));
            double b3 = l3.Values["bRad"];
            o.Set("bRad", new JsonObject().Set("level1Reported", l1.Values["bReportedRad"]).Set("level1", l1.Values["bRad"]).Set("level2", l2.Values["bRad"]).Set("level3", b3));
            o.Set("level1OverLevel3", l1.Values["bRad"] / b3).Set("level2OverLevel3", l2.Values["bRad"] / b3);
            o.Set("quasiStaticRatio", l2.Values["quasiStaticRatio"]);
            StackTime(pr, "coatings.nonlinear_compare");
            return Tail(o, pr);
        }
    }
}
