// PopulationDevice.cs -- a user population (PopulationResponse) of a spatial element in device form, uncoupled or coupled to the plasma: the C source of its
// expressions (CompiledExpression.ToC; variables written v_name) and the constants, for a device kernel that integrates the states at
// every transverse point as PopulationRun.IntegrateAlone / Finish do.
//
// Classes: PopulationDeviceSpec (Rates, Index, IndexIm, Absorbed, Emission, EmissionEnergy, InitialM3, StateEnergy, Report)
//   PopulationResponse.SpatialDeviceReason (null when the device can run it) / DeviceForm(omega0)
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Models;

namespace UltrafastEngine.Physics
{
    /// <summary>What a device back-end needs to run one uncoupled population (see the file header).</summary>
    public sealed class PopulationDeviceSpec
    {
        /// <summary>The state names; the C source reads state q as v_name.</summary>
        public string[] States;
        /// <summary>C expressions in the variables v_name (null: zero / no emission). <see cref="Variables"/> lists every variable.</summary>
        public string[] Rates, Emission, EmissionEnergy;
        public string Index, IndexIm, Absorbed;
        /// <summary>Coupled to the plasma: what the states add to d rho / dt (C expression, null for none).</summary>
        public string RhoRate;
        public string[] Variables;
        public double[] InitialM3, StateEnergy;
        /// <summary>The index n0 of the expressions.</summary>
        public double N0;
        /// <summary>Doubles per transverse point of one evaluation: absorbed, emitted, stored change, after window, initial stored (J/m^3),
        /// largest dark absorbed power (W/m^3), its sample (time order), non-linear after-window states (bit mask), error flag, then the peak
        /// and the end value of every state.</summary>
        public const int Head = 9;
        /// <summary>The most states a device runs (the non-linear after-window bit mask and the private state arrays).</summary>
        public const int MaxStates = 16;
        /// <summary>The most states of the coupled rk4 system (plasma and populations).</summary>
        public const int MaxCoupledStates = 32;
        public int Stride => Head + 2 * States.Length;
        /// <summary>Set by the spatial problem: books the per-point results of one evaluation at depth z.</summary>
        public Action<double, double[]> Report;
    }

    public sealed partial class PopulationResponse
    {
        /// <summary>Why the spatial device kernels cannot run this population (null when they can).</summary>
        public string SpatialDeviceReason
        {
            get
            {
                const string cpu = "; the CPU runs the element";
                string what = "a population (" + Model.Label + ") ";
                if (Model.IsCallback) return what + "from a history callback" + cpu;
                if (Model.Persist) return what + "that persists between passes" + cpu;
                if (KeyByDepth) return what + "in a coating layer" + cpu;
                if (Model.StateNames.Length > PopulationDeviceSpec.MaxStates) return what + "with more than " + PopulationDeviceSpec.MaxStates + " states" + cpu;
                foreach (var e in Model.AllExpressions().Where(x => x != null))
                {
                    var signals = e.CpuOnlySignals();
                    if (signals.Count > 0) return what + "that reads the signal " + signals[0] + cpu;
                    var used = new HashSet<string>();
                    if (e.ToC(v => "v_" + v, used) == null) return what + "with an expression that has no C form" + cpu;
                    if (used.Contains("E")) return what + "that reads the field E (not defined in envelope propagation)" + cpu;
                }
                return null;
            }
        }

        /// <summary>The population in device form (<see cref="SpatialDeviceReason"/> must be null).</summary>
        public PopulationDeviceSpec DeviceForm(double omega0)
        {
            string C(CompiledExpression e) => e?.ToC(v => "v_" + v);
            var b = new Dictionary<string, double[]> { { "omega0", new[] { omega0 } }, { "k0", new[] { omega0 / Numerics.PhysicalConstants.SpeedOfLightMPerS } }, { "n0", new[] { N0 } } };
            return new PopulationDeviceSpec
            {
                States = Model.StateNames, Variables = Model.Variables, InitialM3 = (double[])Model.InitialM3.Clone(), N0 = N0,
                StateEnergy = Model.StateEnergy.Select(e => e != null ? e.Evaluate(b, 1)[0] : 0).ToArray(),
                Rates = Model.Rates.Select(C).ToArray(), Index = C(Model.Index), IndexIm = C(Model.IndexIm), Absorbed = C(Model.Absorbed),
                RhoRate = C(Model.RhoRate), Emission = Model.EmissionRate.Select(C).ToArray(), EmissionEnergy = Model.EmissionEnergy.Select(C).ToArray()
            };
        }

        /// <summary>Books one device evaluation (<see cref="PopulationDeviceSpec.Stride"/> doubles per point) as <see cref="Tally"/> does.</summary>
        internal void TallyDevice(double[] values, int m, double x, double y, double z, double area, int n, double[] time)
        {
            int S = Model.StateNames.Length, at = m * (PopulationDeviceSpec.Head + 2 * S);
            var peak = new double[S]; var final = new double[S];
            Array.Copy(values, at + PopulationDeviceSpec.Head, peak, 0, S);
            Array.Copy(values, at + PopulationDeviceSpec.Head + S, final, 0, S);
            lock (_lock)
            {
                Book((x, y), area, z, values[at], values[at + 1], values[at + 2], values[at + 3], values[at + 4]);
                Extremes(peak, final, n, values[at + 5], time[(int)values[at + 6]]);
                long mask = (long)values[at + 7];
                for (int q = 0; q < S; q++) if ((mask & (1L << q)) != 0) _nonLinear.Add(Model.StateNames[q]);
            }
        }
    }
}
