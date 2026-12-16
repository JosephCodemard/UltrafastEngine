// Face.cs -- the two end faces of an element (a bulk piece, crystal, gain medium, amplifier crystal, lens, waveplate, Faraday
// rotator, polariser, plate or prism): a coating or a bare Fresnel interface on each, flat, at normal incidence or
// tilted (tiltDeg, "brewster"), with a wedge between them that deviates the beam.
//
// A face lists its coating layers from the outside medium inward. The core thin-film code lists layers from the incident
// medium, so light arriving from inside sees the layers in reverse order; FaceSpec.FromInside does that reversal. The legacy
// plate keys (coating, coatingFront, coatingBack) keep their old evaluation (layers in the order given, whichever side the
// light comes from): FaceSpec.LayersFromOutside = false (docs/design/limitations.md).
//
// Geometry (docs/reference/components.md#tilted-faces-brewster-faces-and-wedges): the element axis is the direction of the
// incoming beam. Each face's tilt is the angle of its normal from that axis, both measured in the same sense, in the x-z
// plane (p along x, s along y). The front face sees the external angle tF for every colour; inside, Snell's law gives
// theta_int(w) = asin(n_out(w) sin tF / n_in(w)); the back face sees theta_int(w) + wedge with wedge = tB - tF; the beam
// leaves at theta_out = asin(n_in sin(theta_int + wedge) / n_out) from the back normal, deviated by tB - theta_out(w0).
//
//   class FaceSpec      one face
//     ICoating Coating; JsonObject CoatingJson; bool Nonlinear; bool Fresnel; bool LayersFromOutside; string Origin
//     double ConicConstant; double Sag(x, y)      conic constant (0 sphere, -1 paraboloid) and the surface height at (x, y) (FaceCurvature.Sag)
//     double TiltRad; bool TiltGiven; bool Brewster     the face's tilt as given ("brewster": resolved by the compiler)
//     bool Acts                                    false: an ideal face (fresnel: false, no coating) that does nothing
//     ICoating FromOutside, FromInside             the coating as seen by light arriving from either side
//   class FaceSet       Front, Back (FaceSpec); bool Legacy (made from the old plate keys); Material Inside, Outside
//     double FrontTiltRad, BackTiltRad, WedgeRad; bool Tilted; double Omega0
//     double InternalAngle(w), BackIncidence(w), ExitAngle(w); double DeviationRad   (signed angles, rad)
//   class FacePasses    the face transfer of a multipass amplifier crystal, applied on every pass
//     FacePasses(InterfaceTerm frontIn, backOut, backIn, frontOut)
//     void Prepare(OmegaAxis axis)                 evaluates the four transfers once per run
//     Dictionary<string,double> Apply(Complex[] ax, Complex[] ay, FrequencyGrid g, bool reverse, bool entry)   losses by mechanism
//     double PowerTransmission(double omega, bool reverse, bool entry, double pFraction)   one face crossing (energy model)
//     CoatingFaceSegment FrontInSegment, BackOutSegment, BackInSegment, FrontOutSegment; Segment(reverse, entry)   nonlinear face coatings
//     double RunSegment(ActiveContext ctx, Complex[] ax, Complex[] ay, FrequencyGrid g, double rep, bool reverse, bool entry, ref double bRad)
//     DispersionPoint Reported(FrequencyGrid g, bool reverse)   carrier phase and delay of one pass's two faces
//     double GroupDelayAt(double omega, bool reverse)            group delay of one pass's two faces (grid planner)
//
// Reference: docs/reference/components.md#faces.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Optics
{
    /// <summary>One end face of an element: a coating (or bare Fresnel), at normal incidence.</summary>
    public sealed class FaceSpec
    {
        private static readonly ICoating Bare = new StackCoating(null, "bare (Fresnel)");
        private ICoating _reversed;

        /// <summary>The coating; null = bare Fresnel interface (or nothing at all when <see cref="Fresnel"/> is false).</summary>
        public ICoating Coating { get; set; }
        /// <summary>False with no coating: an ideal face (index-matched or perfectly anti-reflecting) that does nothing.</summary>
        public bool Fresnel { get; set; } = true;
        /// <summary>True (faces): the stack lists its layers from the outside medium inward. False (old plate keys): the layers are
        /// evaluated in the order given whichever side the light comes from (the behaviour before faces existed).</summary>
        public bool LayersFromOutside { get; set; } = true;
        /// <summary>The JSON of the face's coating (null without one): a "nonlinear" in it makes the face a nonlinear coating in transmission.</summary>
        public Serialization.JsonObject CoatingJson { get; set; }
        /// <summary>True when the face's coating has a "nonlinear" object.</summary>
        public bool Nonlinear => CoatingJson != null && CoatingJson.Has("nonlinear");
        /// <summary>Where the face was set ("faces.front", "coatingBack", ...), for messages.</summary>
        public string Origin { get; set; }
        /// <summary>The tilt of the face normal from the element axis as given (rad; tiltDeg); see <see cref="TiltGiven"/>.</summary>
        public double TiltRad { get; set; }
        /// <summary>True when tiltDeg was given (a number or "brewster").</summary>
        public bool TiltGiven { get; set; }
        /// <summary>tiltDeg "brewster": the compiler sets the tilt so that this face is at Brewster's angle at the carrier.</summary>
        public bool Brewster { get; set; }
        /// <summary>Radius of curvature of the face in the tangential (x) and sagittal (y) planes (m; Smith / Zemax sign: positive = centre of
        /// curvature downstream, so a convex front face has R &gt; 0; +infinity = flat).</summary>
        public double RadiusXM { get; set; } = double.PositiveInfinity;
        public double RadiusYM { get; set; } = double.PositiveInfinity;
        /// <summary>True when the face has a finite radius in either plane.</summary>
        public bool Curved => !double.IsInfinity(RadiusXM) || !double.IsInfinity(RadiusYM);
        /// <summary>Conic constant of the face (dimensionless; 0 = sphere, -1 = paraboloid, below -1 hyperboloid, between -1 and 0 prolate
        /// ellipsoid). Only with a curved face and Rx = Ry. The tracked beam uses the paraxial curvature 1 / R whatever the value.</summary>
        public double ConicConstant { get; set; }
        /// <summary>Surface height (m) at the transverse point (x, y) from the vertex plane (NaN beyond the end of the surface); see <see cref="FaceCurvature.Sag"/>.</summary>
        public double Sag(double x, double y) =>
            FaceCurvature.Sag(double.IsInfinity(RadiusXM) ? 0 : 1 / RadiusXM, double.IsInfinity(RadiusYM) ? 0 : 1 / RadiusYM, ConicConstant, x, y);

        public bool Acts => Coating != null || Fresnel;
        public string Description => !Acts ? "ideal (no reflection)" : Coating?.Description ?? "bare (Fresnel)";

        /// <summary>The coating seen by light arriving from the outside medium (incident medium = outside).</summary>
        public ICoating FromOutside => Coating ?? Bare;

        /// <summary>The coating seen by light arriving from inside the element (incident medium = the element's material).</summary>
        public ICoating FromInside
        {
            get
            {
                if (Coating == null) return Bare;
                if (!LayersFromOutside || !(Coating is StackCoating st) || st.Layers.Count < 2) return Coating;
                if (_reversed == null) _reversed = new StackCoating(st.Layers.Reverse().ToList(), st.Description + " (seen from inside)") { Lidt = st.Lidt };
                return _reversed;
            }
        }
    }

    /// <summary>The front (entrance) and back (exit) faces of an element.</summary>
    public sealed class FaceSet
    {
        public FaceSpec Front { get; set; }
        public FaceSpec Back { get; set; }
        /// <summary>Made from the old plate keys (coating, coatingFront, coatingBack) without a faces object.</summary>
        public bool Legacy { get; set; }
        /// <summary>The element's material and the surrounding medium (set when the faces are compiled).</summary>
        public Material Inside { get; set; }
        public Material Outside { get; set; }
        /// <summary>The resolved tilts of the two face normals from the element axis (rad, same sense; 0 = normal incidence).</summary>
        public double FrontTiltRad { get; set; }
        public double BackTiltRad { get; set; }
        /// <summary>Wedge between the faces: back tilt - front tilt (rad).</summary>
        public double WedgeRad => BackTiltRad - FrontTiltRad;
        /// <summary>True when either face is tilted (the faces then refract at an angle and may deviate the beam).</summary>
        public bool Tilted => FrontTiltRad != 0 || BackTiltRad != 0;
        /// <summary>True when either face has a radius of curvature (the tracked beam is focused or defocused by it).</summary>
        public bool Curved => Front.Curved || Back.Curved;
        /// <summary>The carrier (rad/s) at which the tilts were resolved and the deviation is stated.</summary>
        public double Omega0 { get; set; }
        /// <summary>Index of the surrounding medium and of the inside at the carrier, used by the angle functions (the prism keeps its
        /// carrier-fixed outside index here; other elements use the outside material's dispersion).</summary>
        public Func<double, double> OutsideIndex { get; set; }
        public Func<double, double> InsideIndex { get; set; }

        /// <summary>Internal angle from the front normal (signed): Snell's law at the front face for the fixed external angle.</summary>
        public double InternalAngle(double w)
        {
            if (FrontTiltRad == 0) return 0;
            double s = OutsideIndex(w) * Math.Sin(FrontTiltRad) / InsideIndex(w);
            return Math.Abs(s) < 1 ? Math.Asin(s) : double.NaN;
        }

        /// <summary>Angle of incidence on the back face, from inside (signed): theta_int(w) + wedge.</summary>
        public double BackIncidence(double w) => InternalAngle(w) + WedgeRad;

        /// <summary>Angle of the leaving beam from the back normal (signed); NaN at total internal reflection.</summary>
        public double ExitAngle(double w)
        {
            double s = InsideIndex(w) * Math.Sin(BackIncidence(w)) / OutsideIndex(w);
            return Math.Abs(s) < 1 ? Math.Asin(s) : double.NaN;
        }

        /// <summary>Direction of the leaving beam minus that of the incoming beam at the carrier (rad, signed in the sense of the tilts):
        /// back tilt - exit angle; 0 for parallel faces.</summary>
        public double DeviationRad => WedgeRad == 0 ? 0 : BackTiltRad - ExitAngle(Omega0);

        public string Describe() => "front " + Front.Description + TiltText(FrontTiltRad) + ", back " + Back.Description + TiltText(BackTiltRad);

        private static string TiltText(double t) => t == 0 ? "" : string.Format(System.Globalization.CultureInfo.InvariantCulture, " tilted {0:F4} deg", t * 180 / Math.PI);
    }

    /// <summary>
    /// The faces of a multipass or regenerative amplifier's crystal, crossed on every pass: a forward pass enters through
    /// the front face and leaves through the back face, a reverse pass the other way. Each transfer is an
    /// <see cref="InterfaceTerm"/> (power-normalised, so the energy lost is the face's reflection and absorption).
    /// </summary>
    public sealed class FacePasses
    {
        private readonly InterfaceTerm _frontIn, _backOut, _backIn, _frontOut;
        /// <summary>The nonlinear coatings of the four crossings (null: linear), run before the crossing's transfer (Engine/CoatingFaceSegment.cs).</summary>
        public Engine.CoatingFaceSegment FrontInSegment, BackOutSegment, BackInSegment, FrontOutSegment;
        /// <summary>True when any crossing has a nonlinear coating.</summary>
        public bool HasSegments => FrontInSegment != null || BackOutSegment != null || BackInSegment != null || FrontOutSegment != null;

        /// <summary>The nonlinear coating of the entry (<paramref name="entry"/> true) or exit face of a forward or reverse pass, or null.</summary>
        public Engine.CoatingFaceSegment Segment(bool reverse, bool entry) =>
            entry ? (reverse ? BackInSegment : FrontInSegment) : (reverse ? FrontOutSegment : BackOutSegment);

        /// <summary>
        /// Runs the nonlinear coating of one crossing (before its transfer) on the spectra in place: the Kerr phase and Level 1 carriers of the face, its
        /// B-integral into <paramref name="bRad"/>; returns the energy the segment took (J; carrier absorption), 0 without a segment.
        /// </summary>
        public double RunSegment(Engine.ActiveContext ctx, Complex[] ax, Complex[] ay, FrequencyGrid g, double repRateHz, bool reverse, bool entry, ref double bRad)
        {
            var seg = Segment(reverse, entry);
            if (seg == null) return 0;
            var r = ctx.Record;
            var host = seg.Host(r.Values, r.Notes, ctx.Result?.Warnings ?? r.Notes);
            var p = new PulseField(g, (Complex[])ax.Clone(), (Complex[])ay.Clone(), repRateHz);
            double e0 = p.TotalEnergyJ();
            var q = seg.Execute(ctx, p, host, out _);
            Array.Copy(q.Ax, ax, ax.Length); Array.Copy(q.Ay, ay, ay.Length);
            bRad += host.BIntegralRad;
            return e0 - q.TotalEnergyJ();
        }
        private JonesSpectrum _hFrontIn, _hBackOut, _hBackIn, _hFrontOut;

        public FacePasses(InterfaceTerm frontIn, InterfaceTerm backOut, InterfaceTerm backIn, InterfaceTerm frontOut)
        {
            _frontIn = frontIn; _backOut = backOut; _backIn = backIn; _frontOut = frontOut;
        }

        public string Description => (_frontIn ?? _frontOut)?.Description + "; " + (_backOut ?? _backIn)?.Description;

        /// <summary>Evaluates the four transfers on the run's frequency axis (once per run).</summary>
        public void Prepare(OmegaAxis axis)
        {
            _hFrontIn = _frontIn?.Evaluate(axis); _hBackOut = _backOut?.Evaluate(axis);
            _hBackIn = _backIn?.Evaluate(axis); _hFrontOut = _frontOut?.Evaluate(axis);
        }

        /// <summary>Applies the entry (<paramref name="entry"/> true) or exit face of one pass to the spectra (both non-null) in place and returns
        /// the energy each loss mechanism took (J).</summary>
        public Dictionary<string, double> Apply(Complex[] ax, Complex[] ay, FrequencyGrid g, bool reverse, bool entry)
        {
            var losses = new Dictionary<string, double>();
            JonesSpectrum h; InterfaceTerm t;
            if (entry) { h = reverse ? _hBackIn : _hFrontIn; t = reverse ? _backIn : _frontIn; }
            else { h = reverse ? _hFrontOut : _hBackOut; t = reverse ? _frontOut : _backOut; }
            if (h == null) return losses;
            double e0 = EnergyNormalization.ComputeEnergyJFromFreqDomain(ax, ay, g);
            h.Apply(ax, ay, out var bx, out var by);
            Array.Copy(bx, ax, ax.Length);
            Array.Copy(by, ay, ay.Length);
            double e1 = EnergyNormalization.ComputeEnergyJFromFreqDomain(ax, ay, g);
            losses[t.Mechanism] = e0 - e1;
            return losses;
        }

        /// <summary>Power transmission of one face crossing at <paramref name="omega"/>: the entry face (<paramref name="entry"/> true) or
        /// the exit face of a forward or reverse pass, for a beam with the fraction <paramref name="pFraction"/> of its energy in p (x)
        /// and the rest in s (y); 1 when that face does nothing. At normal incidence s and p are the same.</summary>
        public double PowerTransmission(double omega, bool reverse, bool entry, double pFraction = 0.5)
        {
            var t = entry ? (reverse ? _backIn : _frontIn) : (reverse ? _frontOut : _backOut);
            if (t == null) return 1;
            var c = t.Coefficients(omega);
            double ts = c.Ts.Magnitude * c.Ts.Magnitude, tp = c.Tp.Magnitude * c.Tp.Magnitude;
            if (ts == tp) return ts;
            return pFraction * tp + (1 - pFraction) * ts;
        }

        /// <summary>The carrier phase and group delay the two faces of one pass take out of the field (forward: front in, back out;
        /// reverse: back in, front out), as the executor reports them for a linear term.</summary>
        public DispersionPoint Reported(FrequencyGrid g, bool reverse)
        {
            var d = new DispersionPoint();
            foreach (var t in reverse ? new[] { _backIn, _frontOut } : new[] { _frontIn, _backOut })
                if (t != null) { var r = Engine.Executor.Reported(t, g); if (!double.IsNaN(r.GroupDelayS)) d += r; }
            return d;
        }

        /// <summary>Group delay (s) of the two faces of one pass at <paramref name="omega"/> (for the grid planner).</summary>
        public double GroupDelayAt(double omega, bool reverse)
        {
            double s = 0;
            foreach (var t in reverse ? new[] { _backIn, _frontOut } : new[] { _frontIn, _backOut })
                if (t != null) { double v = t.GroupDelayAt(omega); if (!double.IsNaN(v)) s += v; }
            return s;
        }
    }
}
