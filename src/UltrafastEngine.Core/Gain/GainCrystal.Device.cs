// GainCrystal.Device.cs -- the device form of the gain crystal's rate equations (WP G5; Numerics/RateEquationDevice.cs).
//
// What it does. Three routines of GainCrystal are offered to the run's compute back-end as jobs before their CPU code runs:
//   PumpCw   -> CrystalPumpJob mode 0: the whole cw pumping interval (pump sweep per cell, the spectrally resolved inter-pulse ASE of
//               AseModel in both directions, its sub-steps, the exact exponential inversion update, the absorbed-pump tally);
//   Decay    -> CrystalPumpJob mode 1: the decay with ASE (only with an AseModel; the plain exponential decay stays on the host);
//   FastPass -> CrystalPassJob: one energy-model pass with the Frantz-Nodvik-scaled gain per slice and the matching depletion.
// A back-end that declines leaves the job untouched and the CPU code runs. The full-model pass (Pass1D, PassSpatial: the field, SPM,
// the random ASE seed) stays on the host.
//
// Key members (private to GainCrystal):
//   bool DevicePumpCw(double durationS, int steps, bool tally)
//   bool DeviceDecay(double t)
//   bool DeviceFastPass(double[] e, Bins b, int c, double area, bool reverse, out double gained)
using System;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Gain
{
    public sealed partial class GainCrystal
    {
        private CrystalRateTable _devTable;
        private AseModel _devTableAse;

        private static bool DeviceAsked => !(ComputeBackends.Current is CpuBackend) && !(ComputeBackends.Current is Fp32EmulatedBackend);

        private CrystalRateTable DeviceTable()
        {
            if (_devTable != null && ReferenceEquals(_devTableAse, AseDepletion)) return _devTable;
            var t = new CrystalRateTable
            {
                Nz = Nz, Cells = Cells, Dz = Dz, TauS = Medium.LifetimeS, Nt = Nt, CellArea = CellArea, PumpShape = _pumpShape,
                PumpSigmaA = _sap, PumpSigmaE = _sep, PumpPhotonJ = Pump.Kind == "cw" ? H * PumpOmega / (2 * Math.PI) : 0, PumpPowerW = Pump.PowerW, PumpPasses = Pump.Passes
            };
            var m = AseDepletion;
            if (m != null)
            {
                int K = m.Nu.Length; var a = new double[4 * K];
                for (int i = 0; i < K; i++) { a[4 * i] = H * m.Nu[i]; a[4 * i + 1] = m.Etendue(m.Nu[i], m.SolidAngleSr); a[4 * i + 2] = m.SigmaE[i]; a[4 * i + 3] = m.SigmaA[i]; }
                t.Ase = a; t.AseBinHz = m.DNu; t.AsePolarizations = m.Spec.Polarizations;
            }
            _devTableAse = m;
            return _devTable = t;
        }

        private bool DevicePumpCw(double durationS, int steps, bool tally)
        {
            if (!DeviceAsked) return false;
            var job = new CrystalPumpJob { T = DeviceTable(), Mode = 0, DurationS = durationS, Steps = steps, Tally = tally, N2 = (double[])N2.Clone(), Absorbed = new double[Nz * Cells] };
            if (RateEquationDevices.Run(job) != null) return false;
            Array.Copy(job.N2, N2, N2.Length);
            if (tally)
            {
                Array.Clear(AbsorbedPumpJ, 0, Nz);
                for (int j = 0; j < Nz; j++) for (int c = 0; c < Cells; c++) AbsorbedPumpJ[j] += job.Absorbed[j * Cells + c];
                if (Basis == null)
                {
                    // 1-D: as PumpCw, the tally is for the mode cell; scale to the whole pump beam
                    double scale = 1 / (_pumpShape[0] * CellArea[0]);
                    for (int j = 0; j < Nz; j++) AbsorbedPumpJ[j] *= scale;
                }
            }
            return true;
        }

        private bool DeviceDecay(double t)
        {
            if (!DeviceAsked || AseDepletion == null) return false;
            int steps = (int)Math.Min(500, Math.Max(1, Math.Ceiling(10 * t / Medium.LifetimeS)));   // as Decay
            var job = new CrystalPumpJob { T = DeviceTable(), Mode = 1, DurationS = t, Steps = steps, N2 = (double[])N2.Clone() };
            if (RateEquationDevices.Run(job) != null) return false;
            Array.Copy(job.N2, N2, N2.Length);
            return true;
        }

        private bool DeviceFastPass(double[] e, Bins b, int c, double area, bool reverse, out double gained)
        {
            gained = 0;
            if (!DeviceAsked) return false;
            var job = new CrystalPassJob { T = DeviceTable(), Cell = c, AreaM2 = area, Hbar = Hbar, Reverse = reverse, E = (double[])e.Clone(), SigmaE = b.SigmaE, SigmaA = b.SigmaA, Omega = b.Omega, N2 = (double[])N2.Clone() };
            if (RateEquationDevices.Run(job) != null) return false;
            Array.Copy(job.E, e, e.Length); Array.Copy(job.N2, N2, N2.Length);
            gained = job.Gained;
            return true;
        }
    }
}
