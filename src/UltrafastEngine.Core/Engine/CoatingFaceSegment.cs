// CoatingFaceSegment.cs -- a nonlinear coating on a surface of a core element: the `coating.nonlinear` of a mirror or an interface in reflection runs
// the core CoatingNonlinearSegment (Level 1 Kerr, Level 1.5 or Level 1 carriers) on the field just before the surface's linear reflection r(omega);
// a face coating's `nonlinear` runs it in transmission (Level 1 carriers) just before the face's t(omega), in Pre (front face) or Post (back face).
//
// Main classes
//   FaceSegmentSlot     where a segment runs in an element: before the linear term Anchor of CompiledElement.Pre (InPost false, index AtPre) or Post
//                       (InPost true, index AtPost), resolved at the end of the element's compile, after scalarisation and loss filtering.
//                       Executor.RunElement splits Pre and Post there; the fitting plugin's backward propagation does the same with Invert.
//   CoatingFaceSegment  the s and p configurations of one coating at its carrier angle, the polarisation basis (B maps (Ex, Ey) to (Es, Ep)), the
//                       compile key; Execute(ActiveContext, PulseField, CoreSegmentHost, out absorbedJ): picks s or p from the pulse (a pulse that is
//                       one of them is rotated into it, run as a single component and rotated back; a mixed pulse runs in the lab frame with the s
//                       weights, an error above 5 deg as the fitting operator); Invert(PulseField, host, ctx) (Kerr with -n2, carriers passed through);
//                       BPerWAtCarrier / BPerWAtCarrierP and BPerW(pulse) (k0 n2 Leff / A, rad/W, s or p of the pulse: the grid planner's B
//                       estimate; NaN when the area is known only at run time); KeyPath (messages), Transmission.
//   CoreSegmentHost     ICoatingSegmentHost on an element record: notes "coating.nonlinear (what)", warnings "Element 'id' coating.nonlinear (what)",
//                       input errors "element 'id' coating.nonlinear"; values into the record (larger wins or summed), the B-integral summed.
//
// Docs: docs/reference/components.md (mirror / interface: nonlinear coating), docs/plugins/coatings.md#level-1-nonlinear-coating.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Engine
{
    /// <summary>Where a nonlinear coating segment runs in an element: before the linear term <see cref="Anchor"/> of Pre.</summary>
    public sealed class FaceSegmentSlot
    {
        public LinearTerm Anchor { get; set; }
        /// <summary>True: the anchor is a term of Post (the back face of an element); false: of Pre.</summary>
        public bool InPost { get; set; }
        /// <summary>Index in Pre the segment runs before (resolved at the end of the compile; -1 for a slot in Post).</summary>
        public int AtPre { get; set; } = -1;
        /// <summary>Index in Post the segment runs before (resolved at the end of the compile; -1 for a slot in Pre).</summary>
        public int AtPost { get; set; } = -1;
        public CoatingFaceSegment Segment { get; set; }
    }

    /// <summary>A nonlinear coating on a surface (see the file header).</summary>
    public sealed class CoatingFaceSegment
    {
        public string ElementId { get; set; }
        /// <summary>The coating configured for s and for p (the same stack, n2, carriers, angle).</summary>
        public CoatingNonlinearSegment S { get; set; }
        public CoatingNonlinearSegment P { get; set; }
        /// <summary>B11, B12, B21, B22: (Es, Ep) = B (Ex, Ey), as the surface's InterfaceTerm.</summary>
        public double[] Basis { get; set; }
        public object CompileKey { get; set; }
        /// <summary>The key path in messages: "coating.nonlinear" (mirror, interface) or "faces.front.coating.nonlinear" (a face).</summary>
        public string KeyPath { get; set; } = "coating.nonlinear";
        /// <summary>True: a face in transmission.</summary>
        public bool Transmission { get; set; }
        public bool HasCarriers { get; set; }
        public string Description { get; set; }
        /// <summary>k0 n2 Leff(omega_c) / A (rad/W) of s, for the grid planner; NaN when the area is not known at compile time.</summary>
        public double BPerWAtCarrier { get; set; } = double.NaN;
        /// <summary>The same for p.</summary>
        public double BPerWAtCarrierP { get; set; } = double.NaN;

        /// <summary>k0 n2 Leff / A (rad/W) for this pulse: p's when the pulse is p at this surface, s's otherwise (a mixed pulse runs with the s weights);
        /// NaN when the area is known only at run time (the grid planner then leaves the coating out).</summary>
        public double BPerW(PulseField p)
        {
            if (p == null || double.IsNaN(BPerWAtCarrierP)) return BPerWAtCarrier;
            double ws = 0, wp = 0;
            for (int i = 0; i < p.Grid.N; i++)
            {
                var es = Basis[0] * p.Ax[i] + Basis[1] * p.Ay[i]; var ep = Basis[2] * p.Ax[i] + Basis[3] * p.Ay[i];
                ws += es.Real * es.Real + es.Imaginary * es.Imaginary; wp += ep.Real * ep.Real + ep.Imaginary * ep.Imaginary;
            }
            return ws <= PureShare * (ws + wp) && wp > 0 ? BPerWAtCarrierP : BPerWAtCarrier;
        }

        /// <summary>Power share below which a polarisation component counts as absent (rounding of the basis rotation).</summary>
        public const double PureShare = 1e-20;

        public CoreSegmentHost Host(Dictionary<string, double> values, List<string> notes, List<string> warnings) =>
            new CoreSegmentHost(ElementId, CompileKey, values, notes, warnings, KeyPath);

        /// <summary>The nonlinear part of the reflection (before r(omega)). <paramref name="absorbedJ"/>: the Level 1.5 absorbed energy, NaN otherwise.</summary>
        public PulseField Execute(ActiveContext ctx, PulseField p, CoreSegmentHost host, out double absorbedJ) => Run(ctx, p, host, 1, false, out absorbedJ);

        /// <summary>Undo the Kerr part (backward propagation: the same segment with -n2 Leff); the carriers pass through with a note.</summary>
        public PulseField Invert(PulseField p, CoreSegmentHost host, ActiveContext ctx = null)
        {
            if (HasCarriers) host.Notes.Add(KeyPath + ": the free carriers cannot be undone (absorption, carrier history): passed through unchanged in backward propagation");
            return Run(ctx, p, host, -1, true, out _);
        }

        private PulseField Run(ActiveContext ctx, PulseField p, CoreSegmentHost host, double sign, bool kerrOnly, out double absorbedJ)
        {
            absorbedJ = double.NaN;
            int n = p.Grid.N;
            double b11 = Basis[0], b12 = Basis[1], b21 = Basis[2], b22 = Basis[3];
            var es = new Complex[n]; var ep = new Complex[n];
            double ws = 0, wp = 0;
            for (int i = 0; i < n; i++)
            {
                es[i] = b11 * p.Ax[i] + b12 * p.Ay[i]; ep[i] = b21 * p.Ax[i] + b22 * p.Ay[i];
                ws += es[i].Real * es[i].Real + es[i].Imaginary * es[i].Imaginary; wp += ep[i].Real * ep[i].Real + ep[i].Imaginary * ep[i].Imaginary;
            }
            double tot = ws + wp;
            if (!(tot > 0)) return p;
            bool pureS = wp <= PureShare * tot, pureP = ws <= PureShare * tot;
            if (!pureS && !pureP)
                // both s and p: the isotropic Kerr term does not depend on the frame; the s weights (s = p at normal incidence; an error above 5 deg)
                return S.Run(p, host, ctx, sign, kerrOnly, out absorbedJ);
            var seg = pureP ? P : S;
            bool yZero = p.Ay.All(z => z == Complex.Zero), xZero = p.Ax.All(z => z == Complex.Zero);
            if (yZero) return seg.Run(p, host, ctx, sign, kerrOnly, out absorbedJ);
            if (xZero)
            {
                var q = seg.Run(p.WithSpectrum(p.Ay, p.Ax), host, ctx, sign, kerrOnly, out absorbedJ);
                return q.WithSpectrum(q.Ay, q.Ax);
            }
            // a pulse that is s (or p) but not along x or y in the lab: run the component in the s-p frame, then back with B^T
            var main = pureS ? es : ep; var other = pureS ? ep : es;
            var r = seg.Run(p.WithSpectrum(main, new Complex[n]), host, ctx, sign, kerrOnly, out absorbedJ);
            var cs = pureS ? r.Ax : other; var cp = pureS ? other : r.Ax;
            var ax = new Complex[n]; var ay = new Complex[n];
            for (int i = 0; i < n; i++) { ax[i] = b11 * cs[i] + b21 * cp[i]; ay[i] = b12 * cs[i] + b22 * cp[i]; }
            return r.WithSpectrum(ax, ay);
        }
    }

    /// <summary>A core segment host on an element record (see the file header).</summary>
    public sealed class CoreSegmentHost : ICoatingSegmentHost
    {
        private readonly Dictionary<string, double> _values;
        private readonly string _key;
        public CoreSegmentHost(string id, object compileKey, Dictionary<string, double> values, List<string> notes, List<string> warnings, string keyPath = "coating.nonlinear")
        {
            ElementId = id; CacheOwner = compileKey; _values = values; Notes = notes; Warnings = warnings; _key = keyPath;
        }
        public string ElementId { get; }
        public string Label(string what) => _key + " (" + what + ")";
        public string Where(string what) => "Element '" + ElementId + "' " + Label(what);
        public string SpecWhere(string what) => "element '" + ElementId + "' " + _key + (what == "freeCarriers" ? ".carriers" : "");
        public object CacheOwner { get; }
        public object WarnOwner => CacheOwner;
        public string TimingKey => "coatingNonlinearS";
        public List<string> Notes { get; }
        public List<string> Warnings { get; }
        /// <summary>The B-integral (rad) the segment added.</summary>
        public double BIntegralRad { get; private set; }
        public void AddValue(string key, double v, bool sum = false)
        {
            if (_values.TryGetValue(key, out var old)) _values[key] = sum ? old + v : Math.Max(old, v);
            else _values[key] = v;
        }
        public bool TryGetValue(string key, out double v) => _values.TryGetValue(key, out v);
        public void AddB(double bRad) => BIntegralRad += bRad;
        public Func<string, Material> Materials => null;
    }
}
