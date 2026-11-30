// FiberRateEquations.Device.cs -- the device form of the fibre rate-equation solver (WP G5; Numerics/RateEquationDevice.cs).
//
// What it does. During Solve() the three expensive parts are offered to the run's compute back-end as jobs: a whole Gauss-Seidel sweep
// (FiberSweepJob: per slice the Illinois regula falsi for N2 with every channel stepped exactly, as SolveSlice), the march of all channels
// at frozen N2 (FiberMarchJob: Newton's residual, the final fluxes) and Newton's finite-difference Jacobian (one FiberMarchJob over the S
// perturbed inversions). A back-end that declines leaves the job untouched and the CPU code of FiberRateEquations.cs runs. The host keeps
// the convergence tests, the stall detection, Newton's linear solve and line search, so both paths make the same decisions.
//
// Key members (all private to the solver):
//   bool DeviceSweep(bool forward, ref double change)   -> true when the device did the sweep (N2 and Q updated)
//   bool DeviceMarch(double[] R, double[] W)            -> true when the device did the march (Q, and R / W when given)
//   double[,] DeviceJacobian(double[] r0)               -> the Jacobian d r_i / d x_j, or null (CPU)
using System;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Gain
{
    public sealed partial class FiberRateEquations
    {
        private bool _deviceOn;
        private FiberRateTable _table;
        private bool _deviceRefused;

        private FiberRateTable Table()
        {
            if (_table != null) return _table;
            int K = Channels.Count; var p = new double[FiberRateTable.Stride * K];
            for (int k = 0; k < K; k++)
            {
                var c = Channels[k]; int o = FiberRateTable.Stride * k;
                p[o] = c.Direction > 0 ? 1 : -1; p[o + 1] = c.Overlap; p[o + 2] = c.SigmaA; p[o + 3] = c.SigmaE; p[o + 4] = c.LossPerM;
                p[o + 5] = c.InputPhotonsPerS; p[o + 6] = c.SourceBandwidthHz > 0 ? c.SourceBandwidthHz : 0; p[o + 7] = c.Polarizations;
            }
            return _table = new FiberRateTable { K = K, S = Slices, Dz = Dz, AreaM2 = DopedAreaM2, Nt = Nt, TauS = TauS, Channels = p };
        }

        /// <summary>False when no device is asked for (the cpu back-end, or outside Solve) or the back-end declined the last job for a reason
        /// that does not change within a solve (it is then not asked again in this solve).</summary>
        private bool DeviceWanted => _deviceOn && !_deviceRefused && !(ComputeBackends.Current is CpuBackend) && !(ComputeBackends.Current is Fp32EmulatedBackend);

        private string Offer(RateJob job)
        {
            string why = RateEquationDevices.Run(job);
            // only reasons that hold for every job of the solve stick (no device, no double precision, a back-end without the kernels); a
            // size or memory refusal depends on the job (a small sweep is refused under auto, the S-times larger Jacobian is not), a busy
            // slot or a device error may pass
            if (why != null && !why.Contains("small problem") && !why.Contains("memory") && !why.Contains("busy") && !why.Contains("failed")) _deviceRefused = true;
            return why;
        }

        private double[] FlatQ()
        {
            int K = Channels.Count, S1 = Slices + 1; var q = new double[K * S1];
            for (int k = 0; k < K; k++) Array.Copy(Q[k], 0, q, k * S1, S1);
            return q;
        }

        private void SetQ(double[] q)
        {
            int K = Channels.Count, S1 = Slices + 1;
            for (int k = 0; k < K; k++) Array.Copy(q, k * S1, Q[k], 0, S1);
        }

        private bool DeviceSweep(bool forward, ref double change)
        {
            if (!DeviceWanted) return false;
            var job = new FiberSweepJob { T = Table(), Forward = forward, N2 = (double[])N2.Clone(), Q = FlatQ() };
            if (Offer(job) != null) return false;
            Array.Copy(job.N2, N2, Slices); SetQ(job.Q); change = job.Change;
            return true;
        }

        private bool DeviceMarch(double[] R, double[] W)
        {
            if (!DeviceWanted) return false;
            int S = Slices;
            var job = new FiberMarchJob { T = Table(), Batch = 1, N2 = (double[])N2.Clone(), R = new double[S], W = new double[S], Q = new double[Channels.Count * (S + 1)] };
            if (Offer(job) != null) return false;
            SetQ(job.Q);
            if (R != null) { Array.Copy(job.R, R, S); Array.Copy(job.W, W, S); }
            return true;
        }

        private double[,] DeviceJacobian(double[] r0)
        {
            if (!DeviceWanted) return null;
            int S = Slices; var n2 = new double[S * S]; var hs = new double[S];
            for (int b = 0; b < S; b++)
            {
                Array.Copy(N2, 0, n2, b * S, S);
                double x = N2[b] / Nt, h = x > 0.5 ? -1e-7 : 1e-7;   // as Jacobian (FiberRateEquations.cs)
                n2[b * S + b] = Nt * (x + h); hs[b] = h;
            }
            var job = new FiberMarchJob { T = Table(), Batch = S, N2 = n2, R = new double[S * S], W = new double[S * S] };
            if (Offer(job) != null) return null;
            var J = new double[S, S];
            for (int b = 0; b < S; b++)
                for (int i = 0; i < S; i++)
                {
                    double R = job.R[b * S + i], W = job.W[b * S + i];
                    double r1 = n2[b * S + i] / Nt - R / (R + W + 1 / TauS);
                    J[i, b] = (r1 - r0[i]) / hs[b];
                }
            // the fluxes and R, W of the caller still belong to the unperturbed N2 (the batch does not touch them)
            return J;
        }
    }
}
