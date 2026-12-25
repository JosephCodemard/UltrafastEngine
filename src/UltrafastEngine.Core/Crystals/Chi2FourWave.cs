// Chi2FourWave.cs -- chi(3) four-wave mixing between the fields of a crystal: the phase-sensitive part of the isotropic vector Kerr
// effect, with E_p = sum of the fields of polarisation p (slow / fast):
//   N_p = i (omega / c) n2 [ (E_p E_p*) E_p + 2/3 (E_q E_q*) E_p + 1/3 E_q E_q E_p* ],  q the other polarisation.
// Self- and cross-phase modulation (the monomials with |A_c|^2 on the output field itself) stay in Chi2Problem.Nonlinear; every other
// monomial A_a A_b conj(A_c) goes to the field of its polarisation whose carrier is nearest to omega_a + omega_b - omega_c, at that
// frequency offset, with the phase (K_a + K_b - K_c - K_d) z - (offset / v_ref) z of the carriers in the co-moving frame.
//
// Chi2Problem (partial): BuildFourWave(vRefInv), AddFourWave(t, nt, z); FourWaveTerms, FourWaveDropped, FourWaveMaxMismatchPerM.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Crystals
{
    public sealed partial class Chi2Problem
    {
        private struct FourWave
        {
            public int A, B, C, D;
            public double Coefficient;      // (omega_d / c) n2 f / A_abcd
            public double PhasePerM;        // d phi / dz
            public Complex[] Carrier;       // e^{-i offset t}, or null for no offset
        }

        /// <summary>A process is kept when its frequency offset is within this fraction of the lowest carrier of its four waves.</summary>
        public const double MaxSidebandOffset = 0.25;

        private FourWave[] _fwm = new FourWave[0];

        /// <summary>Four-wave-mixing monomials kept (self- and cross-phase modulation not counted).</summary>
        public int FourWaveTerms { get; private set; }
        /// <summary>Monomials left out because their frequency lies outside the modelled band of every field of their polarisation.</summary>
        public int FourWaveDropped { get; private set; }
        /// <summary>Largest phase mismatch (rad/m) of a kept monomial against the linear wave at its own frequency: the step control caps the step with it.</summary>
        public double FourWaveMaxMismatchPerM { get; private set; }

        private void BuildFourWave(double vRefInv)
        {
            var list = new List<FourWave>();
            var carriers = new Dictionary<long, Complex[]>();
            var time = _f[0].Grid.Time;
            double dw = _f[0].Grid.DOmega, halfWindow = 0.5 * _n * dw;
            double K(int j) => _f[j].Kz[_f[j].Grid.CarrierIndex];

            // the fields of polarisation pol whose carrier is nearest to omega (two when tied), and that distance
            List<int> Nearest(string pol, double omega, out double nearest)
            {
                nearest = double.PositiveInfinity;
                var to = new List<int>();
                for (int d = 0; d < _K; d++)
                {
                    if (_f[d].Role != pol) continue;
                    double off = Math.Abs(omega - _f[d].Omega0);
                    if (off < nearest - 0.5 * dw) { nearest = off; to.Clear(); to.Add(d); }
                    else if (off <= nearest + 0.5 * dw) to.Add(d);
                }
                return to;
            }

            // The process a + b <-> c + d of the monomial A_a A_b A_c* -> d also drives a, b and c: those outputs must land on their own fields.
            // A partner whose conjugated field is in its pair is a self- or cross-phase monomial (a sideband process), which Nonlinear holds.
            bool Returns(int x, int i, int j, int k) => k == i || k == j || Nearest(_f[x].Role, _f[i].Omega0 + _f[j].Omega0 - _f[k].Omega0, out _).Contains(x);

            void Add(int a, int b, int c, string pol, double f)
            {
                double omega = _f[a].Omega0 + _f[b].Omega0 - _f[c].Omega0;
                var to = Nearest(pol, omega, out double nearest);
                // Kept or dropped as a whole process: the offset omega_a + omega_b - omega_c - omega_d has the same size for all four outputs and is
                // limited by the lowest of the four carriers (and by the window), so no output is kept whose partners are left out. Further out are
                // third-harmonic-like and rectified products, which the envelope model leaves out.
                if (to.Count == 0 || nearest > EdgeStart * halfWindow
                    || to.Any(d => nearest > MaxSidebandOffset * Math.Min(Math.Min(_f[a].Omega0, _f[b].Omega0), Math.Min(_f[c].Omega0, _f[d].Omega0))
                        || !Returns(a, d, c, b) || !Returns(b, d, c, a) || !Returns(c, a, b, d))) { FourWaveDropped++; return; }
                FourWaveTerms++;
                foreach (int d in to)
                {
                    long bins = (long)Math.Round((omega - _f[d].Omega0) / dw);
                    double offset = bins * dw, sum = K(a) + K(b) - K(c);
                    Complex[] carrier = null;
                    if (bins != 0 && !carriers.TryGetValue(bins, out carrier))
                    {
                        carrier = new Complex[_n];
                        for (int i = 0; i < _n; i++) carrier[i] = Complex.FromPolarCoordinates(1, -offset * time[i]);
                        carriers[bins] = carrier;
                    }
                    double area = _b == null ? ModeArea(_f[a].RadiusM, _f[b].RadiusM, _f[c].RadiusM, _f[d].RadiusM) : 1.0;
                    list.Add(new FourWave
                    {
                        A = a, B = b, C = c, D = d, Carrier = carrier, PhasePerM = sum - K(d) - offset * vRefInv,
                        Coefficient = _f[d].Omega0 / PhysicalConstants.SpeedOfLightMPerS * _n2 * f / to.Count / area
                    });
                    long bin = _f[d].Grid.CarrierIndex + bins;
                    if (bin >= 0 && bin < _n && !double.IsNaN(_f[d].Kz[bin])) FourWaveMaxMismatchPerM = Math.Max(FourWaveMaxMismatchPerM, Math.Abs(sum - _f[d].Kz[bin]));
                }
            }

            foreach (var p in new[] { "slow", "fast" })
            {
                var own = new List<int>(); var other = new List<int>();
                for (int j = 0; j < _K; j++) (_f[j].Role == p ? own : other).Add(j);
                // (E_p E_p*) E_p: a <= b, without the self- and cross-phase monomials (c = a or b)
                for (int i = 0; i < own.Count; i++)
                    for (int k = i; k < own.Count; k++)
                        foreach (int c in own)
                            if (c != own[i] && c != own[k]) Add(own[i], own[k], c, p, i == k ? 1 : 2);
                // 2/3 (E_q E_q*) E_p, b != c
                foreach (int a in own)
                    foreach (int b in other)
                        foreach (int c in other)
                            if (b != c) Add(a, b, c, p, 2.0 / 3.0);
                // 1/3 E_q E_q E_p*
                for (int i = 0; i < other.Count; i++)
                    for (int k = i; k < other.Count; k++)
                        foreach (int c in own) Add(other[i], other[k], c, p, (i == k ? 1 : 2) / 3.0);
            }
            _fwm = list.ToArray();
        }

        /// <summary>Adds the four-wave terms of one transverse point to the time-domain rates.</summary>
        private void AddFourWave(Complex[][] t, Complex[][] nt, double z)
        {
            foreach (var w in _fwm)
            {
                var g = Complex.ImaginaryOne * w.Coefficient * Complex.FromPolarCoordinates(1, w.PhasePerM * z);
                Complex[] a = t[w.A], b = t[w.B], c = t[w.C], to = nt[w.D], carrier = w.Carrier;
                if (carrier == null) for (int i = 0; i < _n; i++) to[i] += g * a[i] * b[i] * Complex.Conjugate(c[i]);
                else for (int i = 0; i < _n; i++) to[i] += g * carrier[i] * a[i] * b[i] * Complex.Conjugate(c[i]);
            }
        }
    }
}
