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

        /// <summary>A monomial is a sideband of a field when its frequency is within this fraction of the field's carrier.</summary>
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

            void Add(int a, int b, int c, string pol, double f)
            {
                double omega = _f[a].Omega0 + _f[b].Omega0 - _f[c].Omega0, nearest = double.PositiveInfinity;
                var to = new List<int>();
                for (int d = 0; d < _K; d++)
                {
                    if (_f[d].Role != pol) continue;
                    double off = Math.Abs(omega - _f[d].Omega0);
                    if (off < nearest - 0.5 * dw) { nearest = off; to.Clear(); to.Add(d); }
                    else if (off <= nearest + 0.5 * dw) to.Add(d);
                }
                // a sideband of that field: inside its window and close to its carrier. Further out are third-harmonic-like and rectified
                // products (the envelope model leaves those out), and their conjugate processes are not sidebands of any field
                if (to.Count == 0 || nearest > EdgeStart * halfWindow || nearest > MaxSidebandOffset * _f[to[0]].Omega0) { FourWaveDropped++; return; }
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
