// Fdtd1DVector.Film.cs -- the material terms of the vector FDTD beyond the instantaneous chi3: dispersive layers, n4, delayed Raman and chi2.
//
// Every cell is a "part" of the two nodes it touches (weight dz_c / (dz_left + dz_right)) and of its own E_z. With D / eps0 = eps_inf E + P / eps0:
//   Lorentz poles (the auxiliary-equation method, Taflove and Hagness, Computational Electrodynamics): P'' + g P' + w0^2 P = de w0^2 E, central
//           differences with the drive (E^(n+1) + 2 E^n + E^(n-1)) / 4: the lattice stays stable up to the Courant limit of eps_inf (with the drive
//           E^n the poles lower the permittivity of the Nyquist mode and a layer with eps_inf - xi^2 small blows up),
//   n4:     chi5 (E.E)^2 E,  chi5 = (4/5) n^3 eps0^2 c^2 n4  (dn = n4 I^2 for linear light),
//   Raman:  damped oscillators y'' + (2 / tau2) y' + W^2 y = W^2 E_i E_j, W^2 = 1/tau1^2 + 1/tau2^2 (the Blow-Wood response, unit integral;
//           the auxiliary-equation form follows Goorjian and Taflove, Opt. Lett. 17, 180 (1992)), P_i = g [(1 - b) y_kk E_i + b y_ij E_j],
//           g = (3/2) fR chi3 and the instantaneous chi3 reduced by (1 - fR); b the anisotropic share,
//   chi2:   C-infinity-v about z: P_z = chi_zxx (E_x^2 + E_y^2) + chi_zzz E_z^2, P_x = 2 chi_xzx E_x E_z, P_y = 2 chi_xzx E_y E_z;
//           a sheet is one cell of the chosen side with chi = chi_s / dz.
// The Raman oscillators take E^n (explicit). The part of the poles that is known at step n is stepped first, the part in E^(n+1) adds to the
// permittivity of the Newton system that gives the fields, and the pole is completed after it.
//
// Main classes
//   Fdtd1DVector.FilmTerms   static Build(...) -> null when the plain lattice does; Advance(...), SolveEz(cell, ...), SolveNode(node, ...) -> (Ex, Ey),
//                            BookNode / BookCell (energy taken by the poles and the Raman oscillators).
// Docs: docs/plugins/coatings.md#level-3-dispersive-layers-and-film-laws.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public static partial class Fdtd1DVector
    {
        private static readonly int[] RamanI = { 0, 1, 2, 0, 0, 1 }, RamanJ = { 0, 1, 2, 1, 2, 2 };   // xx, yy, zz, xy, xz, yz

        /// <summary>(tau1, tau2, anisotropic share) of a damped-oscillator response; other kinds have no auxiliary equation here.</summary>
        private static (double tau1, double tau2, double b) Oscillator(IDelayedResponse r, int layer)
        {
            double b = 0;
            if (r is AnisotropicSplitResponse s) { b = s.AnisotropicFraction; r = s.Inner; }
            if (r is DampedOscillatorResponse d) return (d.Tau1, d.Tau2, b);
            throw new JsonException("layer " + layer + ": Level 3 takes damped-oscillator Raman responses (silica, blowWood, dampedOscillator); \"" + r.Description + "\" has no time-domain ADE here; use Level 1.5 or 2");
        }

        /// <summary>The material of one cell. State index 0 and 1 are the cell's copies at its left and right node, 2 at its own centre.</summary>
        private sealed class Part
        {
            public double A3, A5, G, B, Zzz, Zxx, Xzx;
            public double R1, R2, R3;                          // Raman recursion y+ = R1 y - R2 y- + R3 x
            public double[] P1, P2, P3;                        // Lorentz recursion per pole; P3 is the coefficient of each of E^(n+1), 2 E^n, E^(n-1)
            public double K;                                   // sum of P3: what the poles add to the permittivity of the unknown field
            public double[][] EPrev;                           // [site][component]: E^(n-1) seen by the poles
            public double[][][] P, PPrev;                      // [site][component][pole]: sites 0, 1 nodes (x, y), site 2 the cell (z)
            public double[][] Y, YPrev;                        // [site][6]
            public double[][] RamanLast;                       // [site][component]: P_R of the last step
        }

        internal sealed class FilmTerms
        {
            private Part[] _cells;
            private double[] _weightLeft, _weightRight;        // weight of cell c in node c and node c + 1
            private bool[] _node;
            public object[] Cell => _cells;
            public bool CouplesEz { get; private set; }
            public bool HasRaman { get; private set; }
            public bool HasNode(int i) => _node[i];

            public static FilmTerms Build(NonlinearProblem pr, bool kerr, bool chi2, LorentzModel[] fits, List<int> owner, List<double> dz, List<double> chi3,
                int[] first, int[] last, int nA, int firstSub, double dt)
            {
                bool n4 = kerr && pr.N4 != null && pr.N4.Any(x => x != 0);
                bool raman = kerr && pr.RamanFraction != null && pr.RamanFraction.Any(x => x != 0);
                if (!n4 && !raman && !chi2 && fits == null) return null;
                int M = dz.Count;
                var cells = new Part[M];
                var t = new FilmTerms { _cells = cells, _node = new bool[M + 1], _weightLeft = new double[M], _weightRight = new double[M] };
                var spec = chi2 ? pr.Chi2 : null;
                for (int c = 0; c < M; c++)
                {
                    int l = owner[c];
                    if (l < 0) continue;
                    double n = pr.Stack.Layers[l].Material.IndexAt(pr.OmegaC), eps0 = PlasmaEps0;
                    var p = new Part { A3 = chi3[c] };
                    if (n4) p.A5 = 0.8 * n * n * n * eps0 * eps0 * C * C * pr.N4[l];
                    if (raman && pr.RamanFraction[l] != 0 && pr.N2[l] != 0)
                    {
                        var (t1, t2, b) = Oscillator(pr.Raman[l], l);
                        double fR = pr.RamanFraction[l], w2 = 1 / (t1 * t1) + 1 / (t2 * t2), den = 1 + dt / t2;
                        p.G = 1.5 * fR * p.A3; p.A3 *= 1 - fR; p.B = b;
                        p.R1 = (2 - w2 * dt * dt) / den; p.R2 = (1 - dt / t2) / den; p.R3 = w2 * dt * dt / den;
                        t.HasRaman = true;
                    }
                    if (spec != null) { p.Zzz = spec.LayerZzz[l]; p.Zxx = spec.LayerZxx[l]; p.Xzx = spec.LayerXzx[l]; }
                    if (fits != null)
                    {
                        var poles = fits[l].Poles;
                        p.P1 = poles.Select(q => (2 - q.OmegaRadPerS * q.OmegaRadPerS * dt * dt) / (1 + 0.5 * q.GammaRadPerS * dt)).ToArray();
                        p.P2 = poles.Select(q => (1 - 0.5 * q.GammaRadPerS * dt) / (1 + 0.5 * q.GammaRadPerS * dt)).ToArray();
                        p.P3 = poles.Select(q => 0.25 * q.DeltaEps * q.OmegaRadPerS * q.OmegaRadPerS * dt * dt / (1 + 0.5 * q.GammaRadPerS * dt)).ToArray();
                        p.K = p.P3.Sum();
                    }
                    cells[c] = p;
                }
                if (spec != null)
                    foreach (var s in spec.Sheets)
                    {
                        // the cell next to the interface on the chosen side (layers of zero thickness are skipped)
                        int c = -1;
                        if (s.SubstrateSide) { for (int l = s.Index; l < first.Length && c < 0; l++) c = first[l]; if (c < 0) c = firstSub; }
                        else { for (int l = s.Index - 1; l >= 0 && c < 0; l--) if (first[l] >= 0) c = last[l]; if (c < 0) c = nA - 1; }
                        var p = cells[c] ?? (cells[c] = new Part());
                        p.Zzz += s.Zzz / dz[c]; p.Zxx += s.Zxx / dz[c]; p.Xzx += s.Xzx / dz[c];
                    }
                for (int c = 0; c < M; c++)
                {
                    t._weightLeft[c] = dz[c] / (dz[c] + (c > 0 ? dz[c - 1] : dz[c]));
                    t._weightRight[c] = dz[c] / (dz[c] + (c + 1 < M ? dz[c + 1] : dz[c]));
                    var p = cells[c];
                    if (p == null) continue;
                    t._node[c] = t._node[c + 1] = true;
                    if (p.A3 != 0 || p.A5 != 0 || p.Zzz != 0 || p.Zxx != 0 || p.Xzx != 0 || (p.G != 0 && p.B != 0)) t.CouplesEz = true;
                    int np = p.P1?.Length ?? 0;
                    p.P = new double[3][][]; p.PPrev = new double[3][][];
                    for (int s = 0; s < 3; s++)
                    {
                        p.P[s] = new[] { new double[np], new double[np] }; p.PPrev[s] = new[] { new double[np], new double[np] };
                    }
                    p.Y = new[] { new double[6], new double[6], new double[6] }; p.YPrev = new[] { new double[6], new double[6], new double[6] };
                    p.RamanLast = new[] { new double[2], new double[2], new double[2] };
                    p.EPrev = new[] { new double[2], new double[2], new double[2] };
                }
                return t;
            }

            /// <summary>Steps the oscillators to n + 1 from the fields at n (nodes) and n - 1/2 (cells). <paramref name="exPrev"/>, <paramref name="eyPrev"/>
            /// hold E^(n-1) and <paramref name="ezPrev"/> E_z^(n-3/2).</summary>
            public void Advance(double[] ex, double[] ey, double[] ez, double[] exPrev, double[] eyPrev, double[] ezPrev)
            {
                for (int c = 0; c < _cells.Length; c++)
                {
                    var p = _cells[c];
                    if (p == null) continue;
                    // the two node copies (x, y) and the cell (z)
                    for (int s = 0; s < 3; s++)
                    {
                        var P = p.P[s]; var Q = p.PPrev[s];
                        for (int a = 0; a < (s == 2 ? 1 : 2); a++)
                        {
                            double e = s == 2 ? ez[c] : (a == 0 ? ex[c + s] : ey[c + s]);
                            for (int k = 0; k < (p.P1?.Length ?? 0); k++)
                            {
                                double next = p.P1[k] * P[a][k] - p.P2[k] * Q[a][k] + p.P3[k] * (2 * e + p.EPrev[s][a]);
                                Q[a][k] = P[a][k]; P[a][k] = next;
                            }
                            p.EPrev[s][a] = e;
                        }
                        if (p.G == 0) continue;
                        double x, y, z;
                        if (s == 2)
                        {
                            x = 0.25 * (ex[c] + ex[c + 1] + exPrev[c] + exPrev[c + 1]); y = 0.25 * (ey[c] + ey[c + 1] + eyPrev[c] + eyPrev[c + 1]); z = ez[c];
                        }
                        else { x = ex[c + s]; y = ey[c + s]; z = 1.5 * ez[c] - 0.5 * ezPrev[c]; }
                        var Y = p.Y[s]; var W = p.YPrev[s];
                        for (int m = 0; m < 6; m++)
                        {
                            double drive = (RamanI[m] == 0 ? x : RamanI[m] == 1 ? y : z) * (RamanJ[m] == 0 ? x : RamanJ[m] == 1 ? y : z);
                            double next = p.R1 * Y[m] - p.R2 * W[m] + p.R3 * drive;
                            W[m] = Y[m]; Y[m] = next;
                        }
                    }
                }
            }

            private static double PoleSum(double[] p) { double s = 0; foreach (var v in p) s += v; return s; }

            /// <summary>E_z of a cell from (eps_inf - xi^2) E_z + P_z(E) / eps0 = rhs, with E_x, E_y averaged to the cell.</summary>
            public double SolveEz(int c, double q2, double rhs, double guess, double x, double y)
            {
                var p = _cells[c];
                var Y = p.Y[2];
                double trace = Y[0] + Y[1] + Y[2];
                double mzz = p.G * ((1 - p.B) * trace + p.B * Y[2]);
                double r = rhs - PoleSum(p.P[2][0]) - p.G * p.B * (Y[4] * x + Y[5] * y) - p.Zxx * (x * x + y * y);
                q2 += p.K;
                double e = guess;
                for (int it = 0; it < 8; it++)
                {
                    double q = x * x + y * y + e * e, s = p.A3 * q + p.A5 * q * q, ds = p.A3 + 2 * p.A5 * q;
                    double f = (q2 + s + mzz) * e + p.Zzz * e * e - r;
                    double de = f / (q2 + s + mzz + 2 * ds * e * e + 2 * p.Zzz * e);
                    e -= de;
                    if (Math.Abs(de) <= 1e-15 * Math.Abs(e)) break;
                }
                return e;
            }

            /// <summary>E_x, E_y of node i from D = eps E + P(E), with the E_z of its two half cells (<paramref name="zl"/>, <paramref name="zr"/>).</summary>
            public (double x, double y) SolveNode(int i, double epX, double epY, double dx, double dy, double x, double y, double zl, double zr)
            {
                var a = i - 1 >= 0 ? _cells[i - 1] : null; var b = i < _cells.Length ? _cells[i] : null;
                double wa = a != null ? _weightRight[i - 1] : 0, wb = b != null ? _weightLeft[i] : 0;
                if (a != null) { dx -= wa * PoleSum(a.P[1][0]); dy -= wa * PoleSum(a.P[1][1]); }
                if (b != null) { dx -= wb * PoleSum(b.P[0][0]); dy -= wb * PoleSum(b.P[0][1]); }
                double k = (a != null ? wa * a.K : 0) + (b != null ? wb * b.K : 0);
                epX += k; epY += k;
                for (int it = 0; it < 20; it++)
                {
                    double f = epX * x - dx, g = epY * y - dy, j11 = epX, j22 = epY, j12 = 0;
                    for (int side = 0; side < 2; side++)
                    {
                        var p = side == 0 ? a : b;
                        if (p == null) continue;
                        double w = side == 0 ? wa : wb, z = side == 0 ? zl : zr;
                        var Y = p.Y[side == 0 ? 1 : 0];
                        double q = x * x + y * y + z * z, s = p.A3 * q + p.A5 * q * q, ds = p.A3 + 2 * p.A5 * q;
                        double trace = Y[0] + Y[1] + Y[2], gb = p.G * p.B;
                        double mxx = p.G * (1 - p.B) * trace + gb * Y[0], myy = p.G * (1 - p.B) * trace + gb * Y[1], mxy = gb * Y[3], c2 = 2 * p.Xzx * z;
                        f += w * ((s + mxx + c2) * x + mxy * y + gb * Y[4] * z);
                        g += w * ((s + myy + c2) * y + mxy * x + gb * Y[5] * z);
                        j11 += w * (s + 2 * ds * x * x + mxx + c2);
                        j22 += w * (s + 2 * ds * y * y + myy + c2);
                        j12 += w * (2 * ds * x * y + mxy);
                    }
                    double det = j11 * j22 - j12 * j12;
                    double sx = (j22 * f - j12 * g) / det, sy = (j11 * g - j12 * f) / det;
                    x -= sx; y -= sy;
                    if (Math.Abs(sx) + Math.Abs(sy) <= 1e-15 * (Math.Abs(x) + Math.Abs(y))) break;
                }
                return (x, y);
            }

            /// <summary>Adds E . dP of the poles (to <paramref name="absorbed"/>) and of the Raman polarisation (to <paramref name="raman"/>) of one site,
            /// E at the half step; <paramref name="scale"/> = eps0 times the site's thickness.</summary>
            private static void Book(Part p, int site, int comp, double eMid, double eNew, double pRaman, double scale, ref double absorbed, ref double raman)
            {
                if (p.P1 != null)
                {
                    var P = p.P[site][comp]; var Q = p.PPrev[site][comp]; double d = 0;
                    for (int k = 0; k < P.Length; k++) { P[k] += p.P3[k] * eNew; d += P[k] - Q[k]; }
                    absorbed += eMid * d * scale;
                }
                if (p.G != 0) { raman += eMid * (pRaman - p.RamanLast[site][comp]) * scale; p.RamanLast[site][comp] = pRaman; }
            }

            public void BookNode(int i, double xMid, double yMid, double x, double y, double zl, double zr, double scale, ref double absorbed, ref double raman)
            {
                for (int side = 0; side < 2; side++)
                {
                    int c = i - 1 + side;
                    var p = c >= 0 && c < _cells.Length ? _cells[c] : null;
                    if (p == null) continue;
                    int site = side == 0 ? 1 : 0;
                    double w = side == 0 ? _weightRight[c] : _weightLeft[c], z = side == 0 ? zl : zr, px = 0, py = 0;
                    if (p.G != 0)
                    {
                        var Y = p.Y[site]; double iso = (1 - p.B) * (Y[0] + Y[1] + Y[2]);
                        px = p.G * ((iso + p.B * Y[0]) * x + p.B * (Y[3] * y + Y[4] * z));
                        py = p.G * ((iso + p.B * Y[1]) * y + p.B * (Y[3] * x + Y[5] * z));
                    }
                    // scale is per node: the site takes its weight of it
                    Book(p, site, 0, xMid, x, px, w * scale, ref absorbed, ref raman);
                    Book(p, site, 1, yMid, y, py, w * scale, ref absorbed, ref raman);
                }
            }

            public void BookCell(int c, double zMid, double z, double x, double y, double scale, ref double absorbed, ref double raman)
            {
                var p = _cells[c];
                if (p == null) return;
                double pz = 0;
                if (p.G != 0) { var Y = p.Y[2]; pz = p.G * (((1 - p.B) * (Y[0] + Y[1] + Y[2]) + p.B * Y[2]) * z + p.B * (Y[4] * x + Y[5] * y)); }
                Book(p, 2, 0, zMid, z, pz, scale, ref absorbed, ref raman);
            }
        }

        private static double PlasmaEps0 => Eps0;
    }
}
