// Face.cs -- the two end faces of an element (a bulk piece, crystal, gain medium, amplifier crystal, lens, waveplate, Faraday
// rotator, polariser or plate): a coating or a bare Fresnel interface on each, at normal incidence, linear.
//
// A face lists its coating layers from the outside medium inward. The core thin-film code lists layers from the incident
// medium, so light arriving from inside sees the layers in reverse order; FaceSpec.FromInside does that reversal. The legacy
// plate keys (coating, coatingFront, coatingBack) keep their old evaluation (layers in the order given, whichever side the
// light comes from): FaceSpec.LayersFromOutside = false (docs/design/limitations.md).
//
//   class FaceSpec      one face
//     ICoating Coating; bool Fresnel; bool LayersFromOutside; string Origin
//     bool Acts                                    false: an ideal face (fresnel: false, no coating) that does nothing
//     ICoating FromOutside, FromInside             the coating as seen by light arriving from either side
//   class FaceSet       Front, Back (FaceSpec); bool Legacy (made from the old plate keys); Material Inside, Outside
//   class FacePasses    the face transfer of a multipass amplifier crystal, applied on every pass
//     FacePasses(InterfaceTerm frontIn, backOut, backIn, frontOut)
//     void Prepare(OmegaAxis axis)                 evaluates the four transfers once per run
//     Dictionary<string,double> Apply(Complex[] ax, Complex[] ay, FrequencyGrid g, bool reverse, bool entry)   losses by mechanism
//     double PowerTransmission(double omega, bool reverse, bool entry)   one face crossing at one frequency (energy model)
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
        /// <summary>Where the face was set ("faces.front", "coatingBack", ...), for messages.</summary>
        public string Origin { get; set; }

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
        public string Describe() => "front " + Front.Description + ", back " + Back.Description;
    }

    /// <summary>
    /// The faces of a multipass or regenerative amplifier's crystal, crossed on every pass: a forward pass enters through
    /// the front face and leaves through the back face, a reverse pass the other way. Each transfer is an
    /// <see cref="InterfaceTerm"/> (power-normalised, so the energy lost is the face's reflection and absorption).
    /// </summary>
    public sealed class FacePasses
    {
        private readonly InterfaceTerm _frontIn, _backOut, _backIn, _frontOut;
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

        /// <summary>Power transmission of one face crossing at <paramref name="omega"/> (mean of s and p): the entry face
        /// (<paramref name="entry"/> true) or the exit face of a forward or reverse pass; 1 when that face does nothing.</summary>
        public double PowerTransmission(double omega, bool reverse, bool entry)
        {
            var t = entry ? (reverse ? _backIn : _frontIn) : (reverse ? _frontOut : _backOut);
            if (t == null) return 1;
            var c = t.Coefficients(omega);
            return 0.5 * (c.Ts.Magnitude * c.Ts.Magnitude + c.Tp.Magnitude * c.Tp.Magnitude);
        }
    }
}
