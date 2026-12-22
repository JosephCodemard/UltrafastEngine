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
//                       one of them is rotated into it, run as a single component and rotated back; a mixed pulse runs in the lab frame at 0 deg,
//                       at any other angle in the s-p frame with the Jones weights; carriers or a time-varying layer index with a mixed pulse are an
//                       error above 5 deg); Invert(PulseField, host, ctx) (Kerr with -n2, carriers passed through,
//                       a time-varying layer index with the opposite sign); Execute(..., LayerModulationBooking) also returns what the time-varying
//                       layer index did (Physics/CoatingLayerModulation.cs) for the ledger; HasTimeVaryingLayers;
//                       BPerWAtCarrier / BPerWAtCarrierP and BPerW(pulse) (k0 n2 Leff / A, rad/W, s or p of the pulse: the grid planner's B
//                       estimate; NaN when the area is known only at run time); KeyPath (messages), Transmission.
//   CoreSegmentHost     ICoatingSegmentHost on an element record: notes "coating.nonlinear (what)", warnings "Element 'id' coating.nonlinear (what)",
//                       input errors "element 'id' coating.nonlinear"; values into the record (larger wins or summed), the B-integral summed.
//
// Docs: docs/reference/components.md (mirror / interface: nonlinear coating), docs/plugins/coatings.md#level-1-nonlinear-coating.
using System;
using System.Collections.Generic;
using System.Globalization;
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
        /// <summary>True when a layer of the stack has a time-varying index (layer override rules that read time): the reflection runs it as a
        /// first-order term (Physics/CoatingLayerModulation.cs).</summary>
        public bool HasTimeVaryingLayers => S?.TimeVaryingLayers != null || S?.HasPopulations == true;
        /// <summary>True when the segment holds only a time-varying layer index (a coating without "nonlinear"): linear in the field, so the grid
        /// planner does not count it as nonlinear.</summary>
        public bool TimeOnly => S?.TimeOnly ?? false;
        /// <summary>True when the Kerr term includes self-steepening (coating.nonlinear selfSteepening, default true): the segment then conserves the photon
        /// number, not the energy (Executor books the energy change as "self-steepening").</summary>
        public bool SelfSteepening => S?.SelfSteepening ?? false;
        public string Description { get; set; }
        /// <summary>k0 n2 Leff(omega_c) / A (rad/W) of s, for the grid planner; NaN when the area is not known at compile time.</summary>
        public double BPerWAtCarrier { get; set; } = double.NaN;
        /// <summary>The same for p.</summary>
        public double BPerWAtCarrierP { get; set; } = double.NaN;

        /// <summary>k0 n2 Leff / A (rad/W) for this pulse: p's when the pulse is p at this surface, s's when it is s; a mixed pulse (an estimate; the run takes
        /// the Jones weights): s's up to 5 deg, the power-share mixture above;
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
            double tot = ws + wp;
            if (!(tot > 0) || wp <= PureShare * tot) return BPerWAtCarrier;
            if (ws <= PureShare * tot) return BPerWAtCarrierP;
            // both components: the s weights near normal incidence, the power-share mixture above
            return Math.Abs(S?.AoiDeg ?? 0) <= CoatingNonlinearSegment.MaxTwoPolarisationAoiDeg ? BPerWAtCarrier : (ws * BPerWAtCarrier + wp * BPerWAtCarrierP) / tot;
        }

        /// <summary>Power share below which a polarisation component counts as absent (rounding of the basis rotation).</summary>
        public const double PureShare = 1e-20;

        public CoreSegmentHost Host(Dictionary<string, double> values, List<string> notes, List<string> warnings) =>
            new CoreSegmentHost(ElementId, CompileKey, values, notes, warnings, KeyPath);

        /// <summary>The nonlinear part of the reflection (before r(omega)). <paramref name="absorbedJ"/>: the Level 1.5 absorbed energy, NaN otherwise.</summary>
        public PulseField Execute(ActiveContext ctx, PulseField p, CoreSegmentHost host, out double absorbedJ) => Run(ctx, p, host, 1, false, out absorbedJ, null);

        /// <summary>As <see cref="Execute(ActiveContext, PulseField, CoreSegmentHost, out double)"/>; <paramref name="booking"/> receives what the
        /// time-varying layer index did (for the energy ledger).</summary>
        public PulseField Execute(ActiveContext ctx, PulseField p, CoreSegmentHost host, out double absorbedJ, LayerModulationBooking booking) => Run(ctx, p, host, 1, false, out absorbedJ, booking);

        /// <summary>Undo the Kerr part (backward propagation: the same segment with -n2 Leff); the carriers pass through with a note.</summary>
        public PulseField Invert(PulseField p, CoreSegmentHost host, ActiveContext ctx = null)
        {
            if (HasCarriers) host.Notes.Add(KeyPath + ": the free carriers cannot be undone (absorption, carrier history): passed through unchanged in backward propagation");
            if (HasTimeVaryingLayers) host.Notes.Add(KeyPath + ": the time-varying layer index is undone to first order (the same term with the opposite sign) in backward propagation");
            return Run(ctx, p, host, -1, true, out _, null);
        }

        /// <summary>The pulse with the x and y shapes of its carried profile exchanged (for a pulse whose components were exchanged); unchanged when the profile
        /// has one shape.</summary>
        private static PulseField SwapShapes(PulseField q)
        {
            var pr = q.Profile;
            if (pr?.DataY == null) return q;
            var r = q.WithSpectrum(q.Ax, q.Ay);
            r.Profile = new Transverse.TransverseProfile(pr.Basis, (double[])pr.Omega.Clone(), (Complex[])pr.DataY.Clone(), pr.Origin) { Exact = pr.Exact, SampleWeights = (double[])pr.SampleWeights?.Clone(), DataY = (Complex[])pr.Data.Clone() };
            return r;
        }

        private PulseField Run(ActiveContext ctx, PulseField p, CoreSegmentHost host, double sign, bool kerrOnly, out double absorbedJ, LayerModulationBooking booking)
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
            {
                // at exactly 0 deg the isotropic Kerr term does not depend on the frame: run on the lab components
                if (S.AoiDeg == 0) return S.Run(p, host, ctx, sign, kerrOnly, out absorbedJ, 0, booking);
                bool steep = Math.Abs(S.AoiDeg) > CoatingNonlinearSegment.MaxTwoPolarisationAoiDeg;
                if (steep && HasCarriers && !kerrOnly)
                    throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture,
                        "{0}: the pulse has both polarisation components (s {1:G3}, p {2:G3} of the power) at an angle of incidence of {3:G4} deg; a coating with free carriers takes two polarisations only at near-normal incidence (|angle| <= {4:G2} deg), "
                        + "because the carriers of the s and p standing waves differ. Make the light s or p at this surface (a polariser or a waveplate before it), reduce the angle to {4:G2} deg or less, or leave out \"carriers\" (the Kerr effect alone takes s and p at any angle).",
                        host.Where("coating"), ws / tot, wp / tot, S.AoiDeg, CoatingNonlinearSegment.MaxTwoPolarisationAoiDeg));
                if (steep && HasTimeVaryingLayers)
                    throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture,
                        "{0}: the pulse has both polarisation components (s {1:G3}, p {2:G3} of the power) at an angle of incidence of {3:G4} deg; a time-varying layer index takes two polarisations only at near-normal incidence (|angle| <= {4:G2} deg), "
                        + "because the s and p standing waves in the layers differ. Make the light s or p at this surface (a polariser or a waveplate before it), or reduce the angle to {4:G2} deg or less.",
                        host.Where("coating"), ws / tot, wp / tot, S.AoiDeg, CoatingNonlinearSegment.MaxTwoPolarisationAoiDeg));
                // oblique incidence: the Jones weights in the s-p frame (S has x = s), then back with B^T
                return Rotated(S, es, ep, ctx, p, host, sign, kerrOnly, out absorbedJ, booking, "the light has both s and p components");
            }
            var seg = pureP ? P : S;
            bool yZero = p.Ay.All(z => z == Complex.Zero), xZero = p.Ax.All(z => z == Complex.Zero);
            if (yZero) return seg.Run(p, host, ctx, sign, kerrOnly, out absorbedJ, 0, booking);
            if (xZero)
            {
                var q = seg.Run(SwapShapes(p.WithSpectrum(p.Ay, p.Ax)), host, ctx, sign, kerrOnly, out absorbedJ, 0, booking);
                return SwapShapes(q.WithSpectrum(q.Ay, q.Ax));
            }
            // a pulse that is s (or p) but not along x or y in the lab: run the component in the s-p frame, then back with B^T
            return Rotated(seg, pureS ? es : ep, new Complex[n], ctx, p, host, sign, kerrOnly, out absorbedJ, booking, "the light is " + (pureS ? "s" : "p") + " along neither axis", pureS ? ep : es);
        }

        /// <summary>Run <paramref name="seg"/> on the components (<paramref name="x"/>, <paramref name="y"/>) and rotate the result back with B^T. With
        /// <paramref name="other"/> given (a pure s or p pulse), the segment's x is that polarisation and the other component comes back as it came in.</summary>
        private PulseField Rotated(CoatingNonlinearSegment seg, Complex[] x, Complex[] y, ActiveContext ctx, PulseField p, CoreSegmentHost host, double sign, bool kerrOnly,
            out double absorbedJ, LayerModulationBooking booking, string why, Complex[] other = null)
        {
            int n = p.Grid.N;
            double b11 = Basis[0], b12 = Basis[1], b21 = Basis[2], b22 = Basis[3];
            var pin = p.WithSpectrum(x, y);
            if (p.Profile != null && p.Profile.Exact && p.Profile.DataY != null && sign > 0)
            {
                // separate x and y shapes do not give the shapes of the s and p components: the 1-D path, the profile marked not exact
                pin.Profile = p.Profile.Clone(); pin.Profile.Exact = false;
                host.Notes.Add(host.Label("coating") + ": the carried profile has separate x and y shapes and " + why + ": the coating runs on the 1-D beam (no Kerr lens) and the profile is marked not exact");
            }
            var r = seg.Run(pin, host, ctx, sign, kerrOnly, out absorbedJ, 0, booking);
            bool isS = ReferenceEquals(seg, S);
            var cs = other == null ? r.Ax : isS ? r.Ax : other; var cp = other == null ? r.Ay : isS ? other : r.Ax;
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
