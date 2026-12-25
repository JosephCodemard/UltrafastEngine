// CoatingChi2.cs -- the second-order susceptibility of a coating: films and interfaces of C-infinity-v symmetry, the axis along the surface normal
// (z from the incident medium into the substrate): P_z / eps0 = chi_zxx (E_x^2 + E_y^2) + chi_zzz E_z^2, P_x / eps0 = 2 chi_xzx E_x E_z,
// P_y / eps0 = 2 chi_xzx E_y E_z. An amorphous film has no bulk chi2: a layer needs the stated symmetry.
//
// Second harmonic of one reflection, undepleted and first order, from Lorentz reciprocity (envelope E = Re{a e^{-i omega t}}):
//   P(z) = eps0 chi(z) : E(z) E(z) / 2 at 2 omega, E(z) = a_s U_s(z) + a_p U_p(z), U the stack's standing wave at the carrier;
//   a_SH(Omega) = i Omega / (2 c n cos theta) int E_rev(z, Omega) . P(z, Omega) / eps0 dz, with E_rev the field of a unit wave at Omega arriving from
//   the direction the second harmonic leaves in, with the opposite in-plane wavevector (from the incident medium: the reflected, "forward", second
//   harmonic; from the substrate: the one sent into the substrate, "back").
//
// Main classes
//   CoatingChi2Spec  LayerZzz / LayerZxx / LayerXzx (m/V per layer), Sheets (interface Index, m^2/V, side of E_z), ByProduct;
//                    static FromJson(JsonObject, layerNames, materialNames, where); IsZero.
//   CoatingChi2      static Pump(stack, omegaC, thetaRad) -> Fields; Kernel(stack, spec, thetaRad, pump, omega, intoSubstrate) -> [out s|p, ss|sp|pp];
//                    Reflect(stack, spec, thetaRad, PulseField (x = s, y = p), areaM2) -> Result (forward and back second harmonic on a grid around 2 omega_c);
//                    Emitter(stack, spec, thetaRad, grid, mainField).Emit(es, ep, area, shArea): the same on the pulse's own grid (the second harmonic in
//                    the main field) or per transverse grid point. Only the light below 1.5 omega_c drives.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    /// <summary>The surface chi2 of one interface: between layer Index - 1 and layer Index (0: the top surface), E_z taken on the named side.</summary>
    public sealed class CoatingChi2Sheet
    {
        public int Index;
        public double Zzz, Zxx, Xzx;   // m^2/V
        public bool SubstrateSide;
    }

    public sealed class CoatingChi2Spec
    {
        public double[] LayerZzz, LayerZxx, LayerXzx;   // m/V
        public List<CoatingChi2Sheet> Sheets = new List<CoatingChi2Sheet>();
        public bool ByProduct;

        public bool HasLayers => LayerZzz.Concat(LayerZxx).Concat(LayerXzx).Any(x => x != 0);
        public bool IsZero => !HasLayers && Sheets.All(s => s.Zzz == 0 && s.Zxx == 0 && s.Xzx == 0);

        public static CoatingChi2Spec FromJson(JsonObject o, IList<string> layerNames, IList<string> materials, string where)
        {
            int n = layerNames.Count;
            var spec = new CoatingChi2Spec { LayerZzz = new double[n], LayerZxx = new double[n], LayerXzx = new double[n] };
            foreach (var k in o.Keys)
                if (k != "layers" && k != "interfaces" && k != "secondHarmonic") throw new JsonException(where + ": unknown key \"" + k + "\" (layers, interfaces, secondHarmonic)");
            string mode = o.GetString("secondHarmonic", "mainField");
            if (mode != "mainField" && mode != "byproduct") throw new JsonException(where + ".secondHarmonic must be \"mainField\" or \"byproduct\"");
            spec.ByProduct = mode == "byproduct";
            var map = o.GetObject("layers");
            if (map != null)
            {
                foreach (var k in map.Keys)
                    if (FilmLayerSelector.SelectKey(layerNames, materials, k) == null)
                        throw new JsonException(where + ".layers: \"" + k + "\" names no layer of the coating. " + FilmLayerSelector.Describe(layerNames, materials) + ".");
                for (int l = 0; l < n; l++)
                {
                    string key = FilmLayerSelector.FindKey(layerNames, materials, l, map.Keys);
                    if (key == null) continue;
                    var e = map.GetObject(key) ?? throw new JsonException(where + ".layers." + key + " must be {symmetry, zzzMPerV, zxxMPerV, xzxMPerV}");
                    string sym = e.GetString("symmetry", null);
                    if (sym == null)
                        throw new JsonException(where + ": an amorphous film has no bulk chi2 (centrosymmetric); give chi2.layers." + key + ".symmetry \"cinfv\" for a poled or textured film, or chi2.interfaces for the surface term");
                    if (!string.Equals(sym, "cinfv", StringComparison.OrdinalIgnoreCase))
                        throw new JsonException(where + ": chi2 symmetry \"" + sym + "\" is not modelled for a film; give \"cinfv\" (axis along the normal), or model a crystalline layer as a crystal element");
                    spec.LayerZzz[l] = e.GetDouble("zzzMPerV", 0); spec.LayerZxx[l] = e.GetDouble("zxxMPerV", 0); spec.LayerXzx[l] = e.GetDouble("xzxMPerV", 0);
                }
            }
            if (o.Has("interfaces"))
                foreach (var v in o["interfaces"].AsArray())
                {
                    var e = v.AsObject();
                    if (!e.Has("index")) throw new JsonException(where + ".interfaces: each entry needs \"index\" (between layer index - 1 and index; 0 is the top surface)");
                    double i = e.GetDouble("index", -1);
                    if (i != Math.Floor(i) || i < 0 || i > n) throw new JsonException(where + ".interfaces: index must be a whole number from 0 to " + n);
                    string side = e.GetString("side", "incident");
                    if (side != "incident" && side != "substrate") throw new JsonException(where + ".interfaces: side must be \"incident\" or \"substrate\"");
                    spec.Sheets.Add(new CoatingChi2Sheet { Index = (int)i, Zzz = e.GetDouble("zzzM2PerV", 0), Zxx = e.GetDouble("zxxM2PerV", 0), Xzx = e.GetDouble("xzxM2PerV", 0), SubstrateSide = side == "substrate" });
                }
            return spec;
        }
    }

    /// <summary>Second harmonic of a coating in reflection (see the file header).</summary>
    public static class CoatingChi2
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private const double Eps0 = 1.0 / (4e-7 * Math.PI * C * C);
        private static readonly double[] GaussX = { -0.9324695142031521, -0.6612093864662645, -0.2386191860831969, 0.2386191860831969, 0.6612093864662645, 0.9324695142031521 };
        private static readonly double[] GaussW = { 0.1713244923791704, 0.3607615730481386, 0.4679139345726910, 0.4679139345726910, 0.3607615730481386, 0.1713244923791704 };

        /// <summary>The carrier solutions that drive the second harmonic.</summary>
        public sealed class Fields
        {
            public PolSolution S, P;
            public double OmegaC, Cos0;
        }

        public static Fields Pump(FilmStack stack, double omegaC, double thetaRad)
        {
            double xi = stack.Incident.IndexAt(omegaC) * Math.Sin(thetaRad);
            return new Fields
            {
                S = ThinFilmFields.Solve(stack.Incident, stack.Substrate, stack.Layers, omegaC, xi, false),
                P = ThinFilmFields.Solve(stack.Incident, stack.Substrate, stack.Layers, omegaC, xi, true),
                OmegaC = omegaC, Cos0 = Math.Cos(thetaRad)
            };
        }

        private struct Vec { public Complex X, Y, Z; }

        /// <summary>
        /// The second-harmonic amplitude per product of carrier amplitudes: k[out, in] with out 0 = s, 1 = p and in 0 = a_s a_s, 1 = a_s a_p, 2 = a_p a_p
        /// (unit vector amplitudes, V/m), so a_SH,out = sum_in k[out, in] product (V/m). <paramref name="intoSubstrate"/>: the wave sent into the substrate
        /// (referred to the substrate surface), else the reflected one (referred to the top surface). Zero where that wave does not propagate.
        /// </summary>
        public static Complex[,] Kernel(FilmStack stack, CoatingChi2Spec spec, double thetaRad, Fields pump, double omega, bool intoSubstrate)
        {
            var k = new Complex[2, 3];
            int n = stack.Layers.Count;
            double n0 = stack.Incident.IndexAt(omega), xi = n0 * Math.Sin(thetaRad);
            var exit = intoSubstrate ? stack.Substrate : stack.Incident;
            var nExit = ThinFilm.ComplexIndex(exit, omega); var cosExit = ThinFilm.CosTheta(nExit, xi);
            if (Math.Abs((nExit * cosExit).Real) < 1e-9) return k;
            var layers = intoSubstrate ? stack.Layers.AsEnumerable().Reverse().ToList() : stack.Layers;
            var from = exit; var to = intoSubstrate ? stack.Incident : stack.Substrate;
            var rs = ThinFilmFields.Solve(from, to, layers, omega, xi, false);
            var rp = ThinFilmFields.Solve(from, to, layers, omega, xi, true);
            double xiC = pump.S.Xi;
            Complex s0Rev = cosExit;
            var prefactor = Complex.ImaginaryOne * omega / (2 * C * nExit * cosExit) / 2;   // the last 1/2: P at 2 omega of a real field a cos(omega t)

            // y in layer l is measured from its substrate side; the reversed stack counts from the other side
            void Add(double weight, int l, double y, int side, double zzz, double zxx, double xzx)
            {
                var fs = pump.S.Layers[l]; var fp = pump.P.Layers[l];
                var us = new Vec { Y = fs.At(y).B };
                var (bp, cp) = fp.At(y);
                int lr = intoSubstrate ? n - 1 - l : l; double yr = intoSubstrate ? stack.Layers[l].ThicknessM - y : y;
                var es = rs.Layers[lr]; var ep = rp.Layers[lr];
                var (brp, crp) = ep.At(yr);
                Complex nPump = fp.Nc, nRev = ep.Nc;
                // a sheet on an interface: B and C (tangential) are continuous, E_z takes the index of the named side
                if (side >= 0)
                {
                    nPump = side == n ? ThinFilm.ComplexIndex(stack.Substrate, pump.OmegaC) : side < 0 ? nPump : side == n + 1 ? ThinFilm.ComplexIndex(stack.Incident, pump.OmegaC) : pump.P.Layers[side].Nc;
                    nRev = ThinFilm.ComplexIndex(side == n ? stack.Substrate : side == n + 1 ? stack.Incident : stack.Layers[side].Material, omega);
                }
                var up = new Vec { X = pump.Cos0 * bp, Z = pump.Cos0 * ThinFilmFields.LongitudinalE(cp, xiC, nPump) };
                var rvs = es.At(yr).B;
                // reciprocal p field: in the reversed stack's own frame the signs of E_x and E_z are those of the direct one
                Complex rx = s0Rev * brp, rz = (intoSubstrate ? 1.0 : -1.0) * s0Rev * ThinFilmFields.LongitudinalE(crp, xi, nRev);
                void Product(int i, Vec u, Vec v, double mult)
                {
                    Complex pz = zxx * (u.X * v.X + u.Y * v.Y) + zzz * u.Z * v.Z, px = xzx * (u.X * v.Z + u.Z * v.X), py = xzx * (u.Y * v.Z + u.Z * v.Y);
                    k[0, i] += mult * weight * rvs * py;
                    k[1, i] += mult * weight * (rx * px + rz * pz);
                }
                Product(0, us, us, 1); Product(1, us, up, 2); Product(2, up, up, 1);
            }

            for (int l = 0; l < n; l++)
            {
                double zzz = spec.LayerZzz[l], zxx = spec.LayerZxx[l], xzx = spec.LayerXzx[l], d = stack.Layers[l].ThicknessM;
                if ((zzz == 0 && zxx == 0 && xzx == 0) || !(d > 0)) continue;
                int lr = intoSubstrate ? n - 1 - l : l;
                double beta = Math.Max(rp.Layers[lr].Beta.Magnitude, 2 * pump.P.Layers[l].Beta.Magnitude);
                int panels = Math.Max(1, (int)Math.Ceiling(d * beta / (Math.PI / 4)));
                double h = d / panels;
                for (int q = 0; q < panels; q++)
                    for (int j = 0; j < GaussX.Length; j++) Add(0.5 * h * GaussW[j], l, h * (q + 0.5 * (1 + GaussX[j])), -1, zzz, zxx, xzx);
            }
            if (n > 0)
                foreach (var sh in spec.Sheets)
                {
                    int i = sh.Index;
                    // the field point: interface i is the top of layer i (y = d), or the bottom of the last layer
                    int l = i < n ? i : n - 1; double y = i < n ? stack.Layers[i].ThicknessM : 0;
                    // the medium of the named side: a layer index, n = substrate, n + 1 = incident medium
                    int side = sh.SubstrateSide ? i : i == 0 ? n + 1 : i - 1;
                    Add(1, l, y, side, sh.Zzz, sh.Zxx, sh.Xzx);
                }
            for (int o = 0; o < 2; o++)
                for (int i = 0; i < 3; i++) k[o, i] *= prefactor;
            return k;
        }

        /// <summary>What one reflection sends out at the second harmonic. <see cref="Forward"/> and <see cref="Back"/> hold x = s, y = p on a grid around
        /// 2 omega_c with the fundamental's time step; the energies are theirs.</summary>
        public sealed class Result
        {
            public PulseField Forward, Back;
            public double ForwardJ, BackJ;
        }

        /// <summary>Frequencies from this multiple of the carrier up are the second-harmonic band: the drive is the light below it, the second
        /// harmonic is made above it.</summary>
        public const double BandSplit = 1.5;

        /// <summary>
        /// The second harmonic of one reflection of <paramref name="pulse"/> (x = s, y = p at the coating) on a beam of effective area
        /// <paramref name="areaM2"/> (peak intensity = power / area), on its own grid around twice the carrier. The second-harmonic beam of a
        /// Gaussian beam has half that area.
        /// </summary>
        public static Result Reflect(FilmStack stack, CoatingChi2Spec spec, double thetaRad, PulseField pulse, double areaM2)
        {
            var e = new Emitter(stack, spec, thetaRad, pulse.Grid, false);
            var f = e.Emit(pulse.Ax, pulse.Ay, areaM2, areaM2 / 2);
            var res = new Result { Forward = new PulseField(e.Grid, f.Fs, f.Fp, pulse.RepRateHz), Back = new PulseField(e.Grid, f.Bs, f.Bp, pulse.RepRateHz) };
            res.ForwardJ = res.Forward.TotalEnergyJ(); res.BackJ = res.Back.TotalEnergyJ();
            return res;
        }

        /// <summary>
        /// The second harmonic of one coating for pulses on one grid: the stack's response per frequency bin is solved once and kept, so many
        /// transverse grid points cost one transfer-matrix pass. The output is on <see cref="Grid"/>: the pulse's own grid
        /// (<c>mainField</c>; its centre must sit on the frequency lattice, the harmonic is then a whole-bin shift), or a grid of the same step
        /// around twice the carrier. <see cref="Emit"/> may run on several threads.
        /// </summary>
        public sealed class Emitter
        {
            public FrequencyGrid Grid { get; }
            private readonly FilmStack _stack; private readonly CoatingChi2Spec _spec; private readonly double _theta, _omegaC, _areaIndex;
            private readonly FrequencyGrid _in;
            private readonly int _shift;   // output bin j takes the product's bin j + shift (modulo N: a sampled product's spectrum is periodic)
            private readonly Fields _pump;
            private readonly Complex[][,] _forward, _back;

            public Emitter(FilmStack stack, CoatingChi2Spec spec, double thetaRad, FrequencyGrid grid, bool mainField)
            {
                _stack = stack; _spec = spec; _theta = thetaRad; _in = grid; _omegaC = grid.CarrierOmega;
                _areaIndex = stack.Incident.IndexAt(_omegaC);
                Grid = mainField ? grid : FrequencyGrid.Create(grid.N, grid.DTime, 2 * grid.CarrierOmega);
                _shift = (int)Math.Round((Grid.OmegaCenter - 2 * grid.OmegaCenter) / grid.DOmega);
                _pump = Pump(stack, _omegaC, thetaRad);
                _forward = new Complex[grid.N][,]; _back = new Complex[grid.N][,];
            }

            /// <summary>The second harmonic of the pump spectra <paramref name="es"/>, <paramref name="ep"/> (sqrt(W) conventions of
            /// <see cref="PulseField"/>) on a beam of area <paramref name="areaM2"/>, as spectra of a beam of area <paramref name="shAreaM2"/>:
            /// reflected (Fs, Fp) and into the substrate (Bs, Bp). Only the light below <see cref="BandSplit"/> times the carrier drives.</summary>
            public (Complex[] Fs, Complex[] Fp, Complex[] Bs, Complex[] Bp) Emit(Complex[] es, Complex[] ep, double areaM2, double shAreaM2)
            {
                int n = _in.N;
                double split = BandSplit * _omegaC;
                double toField = Math.Sqrt(2 / (Eps0 * C * _areaIndex * areaM2));   // |a| (V/m) per sqrt(W)
                Complex[] Time(Complex[] a)
                {
                    var low = new Complex[n];
                    for (int i = 0; i < n; i++) if (_in.OmegaAbsolute[i] < split) low[i] = a[i];
                    return low.All(z => z == Complex.Zero) ? low : SpectralTransform.FreqToTime(low);
                }
                var ats = Time(es); var atp = Time(ep);
                var prod = new[] { new Complex[n], new Complex[n], new Complex[n] };
                for (int i = 0; i < n; i++)
                {
                    Complex s = ats[i] * toField, p = atp[i] * toField;
                    prod[0][i] = s * s; prod[1][i] = s * p; prod[2][i] = p * p;
                }
                var spec3 = prod.Select(x => x.All(z => z == Complex.Zero) ? new Complex[n] : SpectralTransform.TimeToFreq(x)).ToArray();
                double peak = 0;
                foreach (var x in spec3) foreach (var z in x) peak = Math.Max(peak, z.Real * z.Real + z.Imaginary * z.Imaginary);
                var fs = new Complex[n]; var fp = new Complex[n]; var bs = new Complex[n]; var bp = new Complex[n];
                if (!(peak > 0)) return (fs, fp, bs, bp);
                for (int j = 0; j < n; j++)
                {
                    int i = ((j + _shift) % n + n) % n;
                    double w = Grid.OmegaAbsolute[j];
                    if (!(w >= split)) continue;
                    double m = 0;
                    for (int q = 0; q < 3; q++) m = Math.Max(m, spec3[q][i].Real * spec3[q][i].Real + spec3[q][i].Imaginary * spec3[q][i].Imaginary);
                    if (!(m > 1e-20 * peak)) continue;
                    for (int side = 0; side < 2; side++)
                    {
                        // two threads may solve the same bin: the result is the same
                        var cache = side == 0 ? _forward : _back;
                        var k = cache[j] ?? (cache[j] = Kernel(_stack, _spec, _theta, _pump, w, side == 1));
                        var medium = side == 1 ? _stack.Substrate : _stack.Incident;
                        double toAmplitude = Math.Sqrt(Eps0 * C * medium.IndexAt(w) * shAreaM2 / 2);
                        // the power through the surface goes with the normal component: the beam's cross-section changes with the angle in the substrate
                        if (side == 1)
                        {
                            double xi = _stack.Incident.IndexAt(w) * Math.Sin(_theta);
                            var cosOut = ThinFilm.CosTheta(ThinFilm.ComplexIndex(medium, w), xi);
                            toAmplitude *= Math.Sqrt(Math.Max(0, cosOut.Real) / Math.Cos(_theta));
                        }
                        Complex os = k[0, 0] * spec3[0][i] + k[0, 1] * spec3[1][i] + k[0, 2] * spec3[2][i];
                        Complex op = k[1, 0] * spec3[0][i] + k[1, 1] * spec3[1][i] + k[1, 2] * spec3[2][i];
                        if (side == 0) { fs[j] = os * toAmplitude; fp[j] = op * toAmplitude; }
                        else { bs[j] = os * toAmplitude; bp[j] = op * toAmplitude; }
                    }
                }
                return (fs, fp, bs, bp);
            }
        }
    }
}
