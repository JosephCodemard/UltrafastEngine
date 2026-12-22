// CellModeBeam.cs -- the beam model kind "cellMode": the Kerr-matched mode of a two-mirror multi-pass cell (CellMode.cs) as the
// beam of an element, the system's inputBeam or the run's inputBeam override.
//
// Main classes and signatures:
//   CellModeBeam.ToGaussian(ModelSpec, double omega0, Func<double> peakPowerW) -> JsonObject   solve the cell and return the
//       "gaussian" beam spec of the matched mode at offsetM of traversal "pass" (per axis: w0, waist position from there)
//   CellModeBeam.FromSpec(ModelSpec) -> IBeamModel                                             the same as a GaussianBeam
using System;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Lasers
{
    public static class CellModeBeam
    {
        public static IBeamModel FromSpec(ModelSpec s)
        {
            if (!s.Json.Has("wavelengthM") || !s.Json.Has("peakPowerW")) throw new ModelException(s.Origin + ": cellMode beam needs wavelengthM and peakPowerW here.");
            return GaussianBeam.FromSpec(new ModelSpec("gaussian", ToGaussian(s, 0, null), s.Source, s.Origin));
        }

        /// <summary>Is this beam object of kind "cellMode"?</summary>
        public static bool Is(JsonObject j) => j != null && string.Equals(j.GetString("kind"), "cellMode", StringComparison.OrdinalIgnoreCase);

        public static JsonObject ToGaussian(ModelSpec s, double omega0, Func<double> peakPowerW)
        {
            var req = new JsonObject();
            foreach (var kv in s.Json) req.Set(kv.Key, kv.Value);
            if (!req.Has("wavelengthM")) req.Set("wavelengthM", 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / omega0);
            if (!req.Has("peakPowerW"))
            {
                if (peakPowerW == null) throw new ModelException(s.Origin + ": cellMode beam needs peakPowerW (there is no input pulse to take it from here).");
                req.Set("peakPowerW", peakPowerW());
            }
            int pass = req.GetInt("pass", 1);
            if (pass < 1) throw new ModelException(s.Origin + ": cellMode beam: pass counts the traversals from 1.");
            double offset = req.GetDouble("offsetM", 0), m2 = req.GetDouble("m2", 1);
            if (!(m2 >= 1)) throw new ModelException(s.Origin + ": cellMode beam: m2 is at least 1.");
            var sol = CellModeSolver.Run(req);
            if (!sol.Matched) throw new ModelException(s.Origin + ": cellMode beam: no matched mode: " + sol.Report.GetString("message", "unstable"));
            if (!(offset >= 0 && offset <= sol.SeparationM * (1 + 1e-12))) throw new ModelException(s.Origin + ": cellMode beam: offsetM must lie between 0 and separationM.");
            double lam = sol.WavelengthM;
            var (px, index) = sol.At(false, pass, offset);
            var (py, _) = sol.At(true, pass, offset);
            Complex qx = 1 / px, qy = 1 / py;   // reduced q^ = q / n
            return new JsonObject().Set("kind", "gaussian").Set("wavelengthM", lam).Set("n", index).Set("m2", m2)
                .Set("w0xM", Math.Sqrt(m2 * lam * qx.Imaginary / Math.PI)).Set("w0yM", Math.Sqrt(m2 * lam * qy.Imaginary / Math.PI))
                .Set("zWaistXM", -qx.Real * index).Set("zWaistYM", -qy.Real * index);
        }
    }
}
