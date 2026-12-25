// TimeVaryingIndex.cs -- index and attenuation overrides that depend on time, pass or element (docs/reference/models.md#time-in-the-index).
//
// An add or transform rule on a material's index or attenuation may read t (co-moving time), t_lab (lab time), pass (0-based count of
// earlier passes through elements of the material) and perPass / byElement signals. Every element of that material that propagates
// (bulk, gap, medium, plates, fibres: Engine/Compiler.cs CompileBulk) gets its own copy of the material bound to a ModifierContext:
//
//   static part   n(omega, t_ref) in the element's linear terms (dispersion, absorption), with the reference t = 0 (the centre of the
//                 pulse frame) and t_lab = the lab time at which the frame centre enters the element, at the current pass;
//   time part     Delta n(t) = [n(omega0, t) - n(omega0, t_ref)] + i [k(omega0, t) - k(omega0, t_ref)], a time-domain response of the
//                 element's nonlinear segment (k from the attenuation: k = alpha c / (2 omega)), only when a rule reads time.
//
// The sum is n(omega, t) to first order in the rate of change when the time-varying part does not depend on frequency; otherwise its dispersion is dropped (the
// executor warns when that changes the phase by more than 0.01 rad over the pulse spectrum, or when the change is on the optical-cycle
// scale in the envelope model).
//
//   sealed class TimeVaryingIndexResponse : IDispersiveResponse, ISignalReader
//     TimeVaryingIndexResponse(ModifierContext ctx, IRefractiveIndex index, IAttenuation attenuation, bool carrierResolved)
//     void Evaluate(ResponseContext c, double[] dnRe, double[] dnIm)        Delta n(t) at the carrier c.Omega0; pure, thread-safe; reads the
//                                                                          callback signals sampled once per element (c.Signals)
//     bool Absorbs                                                         the attenuation varies in time (energy change booked as absorption)
//     bool DependsOnLabTime                                                a rule reads t_lab: it turns along the element (LabModulationStepCap.cs)
//
// The propagators apply Delta n(t) with the weight omega / c at each frequency omega of the light (IDispersiveResponse with a flat factor),
// in every element whatever its self-steepening setting: i (omega / c) F[Delta n A]. This is the phase omega Delta n L / c of an index
// change that does not depend on frequency, group delay Delta n L / c included.
//     string ValidityWarning(double[] t, double[] power, double tArrivalS, double omega0, double bandwidthRadPerS, double lengthM, bool carrierResolved)
//   static class ElementMaterial
//     static bool IsContextual(Material m)            the index or the attenuation has a rule that depends on element, pass or time
//     static bool UsesTime(Material m)
//     static Material Bind(Material m, ModifierContext ctx)                 a clone whose index and attenuation are evaluated for ctx

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>The time-dependent part of an index or attenuation override, as a time-domain response (see the file header).</summary>
    public sealed class TimeVaryingIndexResponse : IDispersiveResponse, ISignalReader, ILabTimeResponse
    {
        /// <summary>True when the index or attenuation rule may read lab time (t_lab, or a model function declared time dependent).</summary>
        public bool DependsOnLabTime => (_index is ModifiedIndex mi && mi.UsesLabTime) || (_attenuation is ModifiedIndex ai && ai.UsesLabTime) || (_attenuation is ModifiedAttenuation ma && ma.UsesLabTime);
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private readonly ModifierContext _ctx;
        private readonly IRefractiveIndex _index;      // ModifiedIndex bound to _ctx, or null when the index does not vary in time
        private readonly IAttenuation _attenuation;    // ModifiedIndex (with exprIm) or ModifiedAttenuation bound to _ctx, or null

        public bool NeedsCarrierResolution { get; }
        public ModifierContext Context => _ctx;
        /// <summary>The element's signals (byElement resolved): the propagators sample its callback signals once per element, on the calling
        /// thread, and pass them in <see cref="ResponseContext.Signals"/> (<see cref="SignalSet.ForResponses"/>).</summary>
        public SignalSet Signals => _ctx.Signals;
        /// <summary>True when the attenuation varies in time (an imaginary Delta n): the element's energy change is then booked as absorption.</summary>
        public bool Absorbs => _attenuation != null;

        // the change acts on each frequency of the light with its own weight omega / c (the phase of an index n over L is omega n L / c),
        // whatever the element's self-steepening: exact for a change that does not depend on frequency, and it carries the group delay
        // Delta n L / c of a slow change (Physics/DispersiveResponses.cs)
        public bool FrequencyResolved => true;
        public void EvaluateSplit(ResponseContext c, double[] dnRe, double[] dnIm, double[] dispRe, double[] dispIm) => Evaluate(c, dispRe, dispIm);
        public System.Numerics.Complex Spectral(double omegaAbs, double omegaRef) => System.Numerics.Complex.One;

        public TimeVaryingIndexResponse(ModifierContext ctx, IRefractiveIndex index, IAttenuation attenuation, bool carrierResolved)
        {
            _ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
            _index = index is ModifiedIndex mi && mi.UsesTime ? index : null;
            _attenuation = (attenuation is ModifiedIndex ai && ai.ChangesAttenuation && ai.UsesTime) || (attenuation is ModifiedAttenuation ma && ma.UsesTime) ? attenuation : null;
            NeedsCarrierResolution = carrierResolved;
        }

        /// <summary>True when there is a time-varying part at all.</summary>
        public bool Any => _index != null || _attenuation != null;

        public string Description =>
            "time-varying " + (_index != null && _attenuation != null ? "index and attenuation" : _index != null ? "index" : "attenuation")
            + " at the carrier, minus its value at the reference (t = 0, t_lab = entry time)" + (NeedsCarrierResolution ? " [carrier-resolved]" : "");

        private static IRefractiveIndex Rebind(IRefractiveIndex n, ModifierContext ctx) => n is ModifiedIndex mi ? mi.WithContext(ctx) : n;
        private static IAttenuation Rebind(IAttenuation a, ModifierContext ctx) =>
            a is ModifiedIndex mi ? (IAttenuation)mi.WithContext(ctx) : a is ModifiedAttenuation ma ? ma.WithContext(ctx) : a;

        /// <summary>Delta n at <paramref name="omega0"/> for the times <paramref name="t"/>, <paramref name="tLab"/> (s), minus the reference.
        /// <paramref name="sampled"/>: the signals with callbacks sampled for this element (null: the run's, callbacks called directly).</summary>
        public void EvaluateAt(double omega0, double[] t, double[] tLab, double[] dnRe, double[] dnIm, SignalSet sampled = null)
        {
            int n = t.Length;
            var ctx = sampled != null && _ctx.Signals != null ? _ctx.WithSignals(sampled.ForElement(_ctx.ElementId)) : _ctx;
            var timed = ctx.AtTimes(t, tLab);
            var om = new double[n];
            for (int i = 0; i < n; i++) om[i] = omega0;
            var w1 = new[] { omega0 };
            if (_index != null)
            {
                var v = new double[n]; Rebind(_index, timed).Evaluate(om, v);
                var r = new double[1]; Rebind(_index, ctx).Evaluate(w1, r);
                for (int i = 0; i < n; i++) dnRe[i] = v[i] - r[0];
            }
            else Array.Clear(dnRe, 0, n);
            if (_attenuation != null && omega0 > 0)
            {
                var a = new double[n]; Rebind(_attenuation, timed).Evaluate(om, a);
                var r = new double[1]; Rebind(_attenuation, ctx).Evaluate(w1, r);
                double s = C / (2 * omega0);   // k = alpha c / (2 omega): a positive imaginary part is absorption
                for (int i = 0; i < n; i++) dnIm[i] = (a[i] - r[0]) * s;
            }
            else Array.Clear(dnIm, 0, n);
        }

        /// <summary>Delta n(t) of one evaluation of the nonlinear rate: the callback signals come sampled in <see cref="ResponseContext.Signals"/>
        /// (sampled once per element on the calling thread), so no user code runs here (this runs on pool threads in a transverse grid).</summary>
        public void Evaluate(ResponseContext c, double[] dnRe, double[] dnIm) => EvaluateAt(c.Omega0, c.T, c.TLab, dnRe, dnIm, c.Signals);

        /// <summary>
        /// A warning when the split into a static part and a part at the carrier is not accurate for this pulse, or null.
        /// (1) The time-varying part depends on frequency: its change between the carrier and the carrier +- <paramref name="bandwidthRadPerS"/>
        /// gives a phase above 0.01 rad over the element (omega L / c times the difference, at the times where the pulse has power).
        /// (2) Envelope model only: the change is on the optical-cycle scale (rate |d Delta n / dt| / |Delta n| above omega0 / 10).
        /// </summary>
        public string ValidityWarning(double[] t, double[] power, double tArrivalS, double omega0, double bandwidthRadPerS, double lengthM, bool carrierResolved)
        {
            int n = t.Length;
            if (n < 3 || !(omega0 > 0)) return null;
            double pMax = 0; for (int i = 0; i < n; i++) pMax = Math.Max(pMax, power[i]);
            if (!(pMax > 0)) return null;
            var lit = Enumerable.Range(0, n).Where(i => power[i] > 1e-4 * pMax).ToArray();
            if (lit.Length == 0) return null;
            var tl = new double[n]; for (int i = 0; i < n; i++) tl[i] = t[i] + tArrivalS;
            var re0 = new double[n]; var im0 = new double[n];
            EvaluateAt(omega0, t, tl, re0, im0);
            var msgs = new List<string>();
            if (bandwidthRadPerS > 0)
            {
                double worst = 0;
                foreach (double w in new[] { omega0 - bandwidthRadPerS, omega0 + bandwidthRadPerS })
                {
                    if (!(w > 0)) continue;
                    var re = new double[n]; var im = new double[n];
                    EvaluateAt(w, t, tl, re, im);
                    foreach (int i in lit) worst = Math.Max(worst, w * lengthM / C * Math.Sqrt(Math.Pow(re[i] - re0[i], 2) + Math.Pow(im[i] - im0[i], 2)));
                }
                if (worst > 0.01)
                    msgs.Add(string.Format(CultureInfo.InvariantCulture, "the time-varying part depends on frequency: between the carrier and {0:G3} rad/s off it, it changes the phase over the element by up to {1:G3} rad, and the engine takes it at the carrier only (exact for a change that does not depend on frequency); make the time-varying part independent of frequency, or split the element in shorter parts", bandwidthRadPerS, worst));
            }
            if (!carrierResolved)
            {
                double dt = t[1] - t[0], rate = 0, amp = 0;
                foreach (int i in lit) amp = Math.Max(amp, Math.Sqrt(re0[i] * re0[i] + im0[i] * im0[i]));
                foreach (int i in lit)
                    if (i > 0 && i < n - 1) rate = Math.Max(rate, Math.Sqrt(Math.Pow(re0[i + 1] - re0[i - 1], 2) + Math.Pow(im0[i + 1] - im0[i - 1], 2)) / (2 * dt));
                if (amp > 0 && rate / amp > 0.1 * omega0)
                    msgs.Add(string.Format(CultureInfo.InvariantCulture, "the index changes at a rate of {0:G3} rad/s, more than a tenth of the carrier frequency, which the envelope model does not resolve; set \"carrierResolved\": true on the rule's model (or physics.fieldMode \"carrier\")", rate / amp));
            }
            return msgs.Count == 0 ? null : string.Join("; ", msgs);
        }
    }

    /// <summary>Per-element copies of a material whose index or attenuation rules depend on the element, the pass or time.</summary>
    public static class ElementMaterial
    {
        public static bool IsContextual(Material m) =>
            m != null && ((m.Index is ModifiedIndex mi && mi.IsContextual) || (m.Attenuation is ModifiedAttenuation ma && ma.IsContextual) || (m.Attenuation is ModifiedIndex ai && ai.IsContextual));

        public static bool UsesTime(Material m) =>
            m != null && ((m.Index is ModifiedIndex mi && mi.UsesTime) || (m.Attenuation is ModifiedAttenuation ma && ma.UsesTime) || (m.Attenuation is ModifiedIndex ai && ai.ChangesAttenuation && ai.UsesTime));

        /// <summary>A clone of <paramref name="m"/> whose index and attenuation are evaluated for <paramref name="ctx"/> (the element, its pass
        /// and the reference times); <paramref name="m"/> itself when nothing in it depends on the context.</summary>
        public static Material Bind(Material m, ModifierContext ctx)
        {
            if (!IsContextual(m)) return m;
            var b = m.Clone();
            bool attIsIndex = ReferenceEquals(m.Attenuation, m.Index);
            if (m.Index is ModifiedIndex mi) b.Index = mi.WithContext(ctx);
            if (attIsIndex) b.Attenuation = (IAttenuation)b.Index;
            else if (m.Attenuation is ModifiedAttenuation ma) b.Attenuation = ma.WithContext(ctx);
            else if (m.Attenuation is ModifiedIndex ai) b.Attenuation = (IAttenuation)ai.WithContext(ctx);
            return b;
        }
    }
}
