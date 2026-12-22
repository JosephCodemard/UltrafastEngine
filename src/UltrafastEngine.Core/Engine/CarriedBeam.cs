// CarriedBeam.cs -- the Kerr-lensed Gaussian beam carried from a kerrLens element to the later elements (docs/reference/components.md#kerr-lensed-beam-after-a-kerrlens-element).
//
// Beam tracking runs at compile time: each element gets the tracked beam at its entrance (BeamIn) and exit (BeamOut), and a 1-D nonlinear
// element without a beam of its own propagates with BeamIn. A kerrLens element self-focuses its beam at run time, with the power of the
// pulse that arrives, so the beam that leaves it differs from BeamOut. The executor keeps that run-time beam on the PathLedger
// (CarriedBeam) and advances it through every later element with the element's own ray matrix, the one the tracker used:
//     M = M_out M_in^-1   (BeamState.Segment of the accumulated matrices),   q^_out = (A q^_in + B) / (C q^_in + D)   (reduced q^ = q / n),
// and a 1-D nonlinear element that used the tracked beam propagates with the carried one instead. The beam leaving a Kerr-lensed element
// is the Gaussian of its exit radius w, slope w' and Lambda = M^2 lambda0 / (pi n): 1/q^ = n w'/w - i n Lambda / w^2.
//
// Main class: CarriedBeam (static).
//   AfterKerrLens(CompiledElement el, BeamState carriedIn, KerrLensExit exit, double n) -> BeamState   the beam at the exit of a lensed element
//                (the exit q inside, then the back face's matrix BeamAtBackVertex -> BeamOut when the faces are tilted or curved)
//   AfterKerrLensMatrix(CompiledElement el, BeamState arriving, KerrLensExit exit) -> BeamState   the same, when the lens is that of the
//                element's own beam: the lensed medium's ray matrix (KerrLensExit) between the front and back face matrices acts on the
//                beam that arrives
//   Inside(CompiledElement el, BeamState carried) -> BeamState    the carried beam behind a tilted or curved front face (BeamIn -> BeamInside)
//   Through(CompiledElement el, BeamState carried, out string problem) -> BeamState                 advanced by the element's matrix, or null
// Limits: the couplings (spatial / angular dispersion) and the ray bundle are the compile-time ones; elements that replace the tracked beam
// (a fibre's mode, a resonator's eigenmode) end the carried beam. Crystals and gain / amplifier elements whose beam is the tracked one use the
// carried beam (Inside) for their beam area (CrystalElement.CarriedBeamInside, GainRun.TrackedOrCarried); an element's own "beam" is kept, and
// spatial elements keep their compile-time beam. A kerrLens element with its own beam self-focuses the arriving beam (AfterKerrLensMatrix).
using System;
using System.Globalization;
using System.Numerics;
using UltrafastEngine.Optics;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Engine
{
    internal static class CarriedBeam
    {
        /// <summary>The beam at the exit of a Kerr-lensed element of index <paramref name="n"/> (the index its beam model was made for), with
        /// the Gouy phase of the lensed beam added to that of the beam that entered (<paramref name="carriedIn"/>, or the tracked one).</summary>
        public static BeamState AfterKerrLens(CompiledElement el, BeamState carriedIn, KerrLensExit exit, double n)
        {
            var baseIn = carriedIn ?? el.BeamIn;
            Complex Q(double w, double slope, double lam) => 1 / new Complex(n * slope / w, -n * lam / (w * w));
            Complex qx = Q(exit.RadiusXM, exit.SlopeX, exit.LambdaXM), qy = Q(exit.RadiusYM, exit.SlopeY, exit.LambdaYM);
            double gouy = baseIn.GouyRad + exit.GouyRad;
            if (el.BeamAtBackVertex != null)
            {
                // the lensed beam ends at the back vertex, inside: the back face (its tilt's magnification and its curvature, the matrix the
                // tracker applied there) takes it out, with the Gouy phase 1/2 arg(A + B / q) of that matrix (0 for a face: B = 0, A > 0)
                var mx = BeamState.Segment(el.BeamAtBackVertex.MatrixX, el.BeamOut.MatrixX);
                var my = BeamState.Segment(el.BeamAtBackVertex.MatrixY, el.BeamOut.MatrixY);
                gouy += 0.5 * (mx[0] + mx[1] / qx).Phase + 0.5 * (my[0] + my[1] / qy).Phase;
                qx = Abcd(qx, mx); qy = Abcd(qy, my);
            }
            return el.BeamOut.WithMode(qx, qy, gouy);
        }

        /// <summary>The beam at the exit of a kerrLens element whose lens is that of its own beam: the run matrix M_back M_K M_front (front and
        /// back the tracker's face matrices, identity without a tilted or curved face) applied to the beam that arrives.</summary>
        public static BeamState AfterKerrLensMatrix(CompiledElement el, BeamState arriving, KerrLensExit exit)
        {
            var qx = arriving.Qx; var qy = arriving.Qy;
            double gouy = arriving.GouyRad;
            void Face(double[] mx, double[] my)
            {
                gouy += 0.5 * (mx[0] + mx[1] / qx).Phase + 0.5 * (my[0] + my[1] / qy).Phase;
                qx = Abcd(qx, mx); qy = Abcd(qy, my);
            }
            if (el.BeamInside != null) Face(BeamState.Segment(el.BeamIn.MatrixX, el.BeamInside.MatrixX), BeamState.Segment(el.BeamIn.MatrixY, el.BeamInside.MatrixY));
            gouy += exit.GouyStep(qx, qy);
            qx = Abcd(qx, exit.MatrixX); qy = Abcd(qy, exit.MatrixY);
            if (el.BeamAtBackVertex != null) Face(BeamState.Segment(el.BeamAtBackVertex.MatrixX, el.BeamOut.MatrixX), BeamState.Segment(el.BeamAtBackVertex.MatrixY, el.BeamOut.MatrixY));
            return el.BeamOut.WithMode(qx, qy, gouy);
        }

        /// <summary>The carried beam advanced through <paramref name="el"/> by the matrix the tracker applied there. Null (with the reason in
        /// <paramref name="problem"/>) when the element is not a plain ray matrix on the tracked beam: the matrix does not take the tracked
        /// entrance beam to the tracked exit beam (a fibre's mode, a resonator's eigenmode replace it).</summary>
        public static BeamState Through(CompiledElement el, BeamState carried, out string problem) => Map(el, carried, el.BeamOut, out problem);

        /// <summary>The carried beam where the element's own beam models start: just behind its tilted or curved front face
        /// (<see cref="CompiledElement.BeamInside"/>); the carried beam itself when the element has no such face.</summary>
        public static BeamState Inside(CompiledElement el, BeamState carried)
        {
            if (el.BeamInside == null || el.BeamIn == null) return carried;
            return Map(el, carried, el.BeamInside, out _) ?? carried;
        }

        private static BeamState Map(CompiledElement el, BeamState carried, BeamState target, out string problem)
        {
            problem = null;
            if (el.BeamIn == null || target == null) { problem = "the tracked beam starts at this element, so the Kerr-lensed beam carried so far ends here"; return null; }
            var mx = BeamState.Segment(el.BeamIn.MatrixX, target.MatrixX);
            var my = BeamState.Segment(el.BeamIn.MatrixY, target.MatrixY);
            double err = Math.Max(Complex.Abs(Abcd(el.BeamIn.Qx, mx) - target.Qx) / Complex.Abs(target.Qx),
                                  Complex.Abs(Abcd(el.BeamIn.Qy, my) - target.Qy) / Complex.Abs(target.Qy));
            if (!(err < 1e-6))
            {
                problem = string.Format(CultureInfo.InvariantCulture, "this element replaces the tracked beam (its ray matrix does not map the tracked entrance beam to its exit beam, mismatch {0:G3}), so the Kerr-lensed beam carried so far ends here", err);
                return null;
            }
            var qx = Abcd(carried.Qx, mx); var qy = Abcd(carried.Qy, my);
            // Gouy phase: the tracker's sum of steps, corrected by the change of 1/2 arg(A + B / q) from the tracked to the carried beam
            double gouy = carried.GouyRad + (target.GouyRad - el.BeamIn.GouyRad)
                        + 0.5 * Wrap((mx[0] + mx[1] / carried.Qx).Phase - (mx[0] + mx[1] / el.BeamIn.Qx).Phase)
                        + 0.5 * Wrap((my[0] + my[1] / carried.Qy).Phase - (my[0] + my[1] / el.BeamIn.Qy).Phase);
            return target.WithMode(qx, qy, gouy);
        }

        private static Complex Abcd(Complex q, double[] m) => (m[0] * q + m[1]) / (m[2] * q + m[3]);

        private static double Wrap(double a)
        {
            while (a > Math.PI) a -= 2 * Math.PI;
            while (a <= -Math.PI) a += 2 * Math.PI;
            return a;
        }
    }
}
