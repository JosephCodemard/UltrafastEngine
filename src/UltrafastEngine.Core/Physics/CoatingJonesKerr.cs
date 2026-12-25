// CoatingJonesKerr.cs -- the Level 1 Kerr effect of a multilayer with both s and p light, at any angle: the Jones form of the weights
// (isotropic film tensor) and the thin core problem that runs it.
//
// Films are amorphous, so chi(3) is isotropic with Kleinman symmetry (Maker and Terhune, Phys. Rev. 137, A801 (1965); Boyd, Nonlinear Optics,
// sec. 4.2): d eps_ij = c3 [ (2/3)(E.E*) d_ij + (1/3) E_i* E_j ], Hermitian. With the field at depth z E = a_s U_s(z) + a_p U_p(z)
// (U: fields for a unit-vector incident field, U_s = (0, U_y, 0), U_p = (U_x, 0, U_z), at the carrier) and the first-order read-out of output a
// (reciprocity, E_rev_p = (U_x, -U_z) in reflection), dA_a(omega) = i (omega / c) / A sum_m G_{a,m}(omega) F[m(t)] with
//   G_{a,m}(omega) = sum_l (n_l N_l n2_l / (n0^2 cos theta0)) int_l E_rev_a(omega) . T_m . U_b(omega) dz / r_a(omega),
// m the cubic monomials of (a_s, a_p, a_s*, a_p*): per output the self term (|a_a|^2 a_a), the cross-phase term (|a_b|^2 a_a) and the coherent
// term (a_b^2 a_a*). At normal incidence the three have the ratio 1 : 2/3 : 1/3 of the core vector Kerr term, times n2 Leff(omega).
//
// Run as dA/dz = (i omega / c) / (A L) sum_k (D_k M_k + M_k D_k) / 2 A over a length L (per class k a Hermitian 2x2 multiplier M_k(t) from the
// envelopes and a real spectral weight D_k = diag(g_s, g_p)): Hermitian, so the energy is kept without self-steepening and the photon number
// with it. To M is added D = [[|a_p|^2, -a_s a_p*], [-a_p a_s*, |a_s|^2]], which annihilates the field (no effect at first order or for a flat
// weight), with the coherent weights: it fixes how the symmetrised form acts on a dispersive weight, so that at normal incidence the segment is the
// core vector Kerr term (G M + M G) / 2 with M = n2 [(|a_s|^2 + |a_p|^2) 1 - (S3 / 3) sigma_y] exactly. The anti-Hermitian part of G (a stack with |r| < 1 or absorbing layers) is dropped, as the single-polarisation weight takes the
// real part; its size is JonesWeights.NonHermitian.
//
// Main classes
//   Monomial, FieldPolynomial      polynomials in (a_s, a_p, a_s*, a_p*) with complex coefficients.
//   CoatingTensorExpansion         static Expand(law, U_s, U_p): d eps_ij of a polarisation law as monomials with 3x3 coefficients; Kerr.
//   CoatingLaws                    what the layers do (n2, and optionally n4 and delayed Raman per layer: Physics/CoatingFilmLaws.cs).
//   CoatingFilmTerm                a term of n4 or Raman; run as (D F[mu a] + mu F^-1[D' A]) / 2 with its adjoint term D', so the form stays Hermitian.
//   JonesKerrTerm, JonesWeights        G_{a,m}(omega) per term; CoatingNonlinearity.JonesWeights(...) builds them (reflection or transmission).
//   CoatingJonesKerrProblem        IPropagationProblem on the state [a_x | a_y] spectra (x = s unless xIsP); CPU only.
// Docs: docs/plugins/coatings.md#two-polarisations-ner-with-a-coating.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Physics
{
    /// <summary>a_s^S a_p^P (a_s*)^SConj (a_p*)^PConj.</summary>
    public readonly struct Monomial : IEquatable<Monomial>
    {
        public readonly int S, P, SConj, PConj;
        public Monomial(int s, int p, int sConj, int pConj) { S = s; P = p; SConj = sConj; PConj = pConj; }
        public Monomial Times(Monomial o) => new Monomial(S + o.S, P + o.P, SConj + o.SConj, PConj + o.PConj);
        public Monomial Conjugate() => new Monomial(SConj, PConj, S, P);
        public bool Equals(Monomial o) => S == o.S && P == o.P && SConj == o.SConj && PConj == o.PConj;
        public override bool Equals(object o) => o is Monomial m && Equals(m);
        public override int GetHashCode() => S + 16 * P + 256 * SConj + 4096 * PConj;
        public override string ToString() => "s^" + S + " p^" + P + " s*^" + SConj + " p*^" + PConj;
    }

    /// <summary>A polynomial in the envelopes with complex coefficients.</summary>
    public sealed class FieldPolynomial
    {
        public Dictionary<Monomial, Complex> Terms { get; } = new Dictionary<Monomial, Complex>();
        public void Add(Monomial m, Complex c)
        {
            if (c == Complex.Zero) return;
            Terms[m] = Terms.TryGetValue(m, out var v) ? v + c : c;
        }
        public static FieldPolynomial operator +(FieldPolynomial a, FieldPolynomial b)
        {
            var r = new FieldPolynomial();
            foreach (var kv in a.Terms) r.Add(kv.Key, kv.Value);
            foreach (var kv in b.Terms) r.Add(kv.Key, kv.Value);
            return r;
        }
        public static FieldPolynomial operator *(FieldPolynomial a, FieldPolynomial b)
        {
            var r = new FieldPolynomial();
            foreach (var x in a.Terms) foreach (var y in b.Terms) r.Add(x.Key.Times(y.Key), x.Value * y.Value);
            return r;
        }
        public static FieldPolynomial operator *(double f, FieldPolynomial a)
        {
            var r = new FieldPolynomial();
            foreach (var kv in a.Terms) r.Add(kv.Key, f * kv.Value);
            return r;
        }
        public FieldPolynomial Conjugate()
        {
            var r = new FieldPolynomial();
            foreach (var kv in Terms) r.Add(kv.Key.Conjugate(), Complex.Conjugate(kv.Value));
            return r;
        }
    }

    /// <summary>A polarisation law: d eps_ij (in units of c3) from the three components of the drive field E.</summary>
    public delegate FieldPolynomial[,] PolarisationLaw(FieldPolynomial[] e);

    /// <summary>Expands a polarisation law over E = a_s U_s + a_p U_p into monomials of the envelopes with 3x3 tensor coefficients.</summary>
    public static class CoatingTensorExpansion
    {
        /// <summary>Isotropic instantaneous Kerr effect: (2/3)(E.E*) d_ij + (1/3) E_i* E_j.</summary>
        public static FieldPolynomial[,] Kerr(FieldPolynomial[] e)
        {
            var conj = new[] { e[0].Conjugate(), e[1].Conjugate(), e[2].Conjugate() };
            var norm = e[0] * conj[0] + e[1] * conj[1] + e[2] * conj[2];
            var r = new FieldPolynomial[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    var t = 1.0 / 3.0 * (conj[i] * e[j]);
                    r[i, j] = i == j ? t + 2.0 / 3.0 * norm : t;
                }
            return r;
        }

        /// <summary>d eps as (monomial, tensor in row-major order) for the drive fields U_s, U_p (3 components each).</summary>
        public static List<(Monomial M, Complex[] T)> Expand(PolarisationLaw law, Complex[] us, Complex[] up)
        {
            var e = new FieldPolynomial[3];
            for (int i = 0; i < 3; i++)
            {
                e[i] = new FieldPolynomial();
                e[i].Add(new Monomial(1, 0, 0, 0), us[i]);
                e[i].Add(new Monomial(0, 1, 0, 0), up[i]);
            }
            var d = law(e);
            var map = new Dictionary<Monomial, Complex[]>();
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    foreach (var kv in d[i, j].Terms)
                    {
                        if (!map.TryGetValue(kv.Key, out var t)) map[kv.Key] = t = new Complex[9];
                        t[3 * i + j] += kv.Value;
                    }
            return map.Select(kv => (kv.Key, kv.Value)).ToList();
        }
    }

    /// <summary>What the layers of a stack do, per layer.</summary>
    public sealed class CoatingLaws
    {
        /// <summary>n2 (m^2/W).</summary>
        public double[] N2;
        /// <summary>n4 (m^4/W^2), or null.</summary>
        public double[] N4;
        /// <summary>The delayed share fR of n2 and its response h(t) per layer, or null.</summary>
        public double[] RamanFraction;
        public Models.IDelayedResponse[] Raman;
    }

    /// <summary>A term of the film laws beyond the instantaneous Kerr effect (n4, delayed Raman): the output component, the component of the envelope
    /// the multiplier acts on and the multiplier's monomial (quadratic for Raman, quartic for n4).</summary>
    public sealed class CoatingFilmTerm
    {
        public int Output, Input;
        public Monomial M;
        /// <summary>Index into <see cref="JonesWeights.Kernels"/> of the delayed kernel on the monomial, or -1 (instantaneous).</summary>
        public int Kernel = -1;
        public Complex[] Full;
        public double[] G;
        public Complex Carrier;
        public double CarrierWeight;
        /// <summary>exp(i psi) on the multiplier, psi the phase of the Hermitian part of G at the carrier.</summary>
        public Complex Phase = Complex.One;
        /// <summary>The adjoint term (output and input exchanged, the conjugate monomial).</summary>
        public int Partner;
    }

    /// <summary>One term of the Jones weights: the output component (0 s, 1 p), the component of the envelope the multiplier acts on and the
    /// cubic monomial.</summary>
    public sealed class JonesKerrTerm
    {
        /// <summary>"self", "xpm" or "coherent".</summary>
        public string Kind;
        public int Output, Input;
        public Monomial M;
        /// <summary>G(omega) (m^3/W) per frequency of the axis, complex (the first-order read-out).</summary>
        public Complex[] Full;
        /// <summary>The real weight the run uses: Re[G(omega) exp(-i psi)], psi = 0 except for the coherent terms.</summary>
        public double[] G;
        /// <summary>G at the carrier.</summary>
        public Complex Carrier;
        /// <summary>The real weight at the carrier.</summary>
        public double CarrierWeight;
    }

    /// <summary>The Level 1 Jones weights of a stack (<see cref="CoatingNonlinearity.JonesWeights"/>).</summary>
    public sealed class JonesWeights
    {
        /// <summary>self s, self p, cross-phase s, cross-phase p, coherent s, coherent p.</summary>
        public List<JonesKerrTerm> Terms;
        /// <summary>exp(i psi) of the coherent coupling into s (into p: its conjugate).</summary>
        public Complex CoherentPhase = Complex.One;
        /// <summary>Largest |G_sp - conj(G_ps)| / |G_sp| at the carrier over the cross-phase and coherent terms.</summary>
        public double NonHermitian;
        public double ReflectanceS, ReflectanceP;
        /// <summary>Frequencies without a finite weight (set to 0 there).</summary>
        public int Invalid;
        /// <summary>Terms of n4 and delayed Raman (empty without them), and the delayed kernels they use (response, true for the anisotropic part h_b).</summary>
        public List<CoatingFilmTerm> FilmTerms = new List<CoatingFilmTerm>();
        public List<(Models.IDelayedResponse response, bool anisotropic)> Kernels = new List<(Models.IDelayedResponse, bool)>();
    }

    public static partial class CoatingNonlinearity
    {
        // term order: self s, self p, xpm s, xpm p, coherent s, coherent p
        private static readonly (string kind, int output, int input, Monomial m)[] JonesTable =
        {
            ("self", 0, 0, new Monomial(2, 0, 1, 0)), ("self", 1, 1, new Monomial(0, 2, 0, 1)),
            ("xpm", 0, 0, new Monomial(1, 1, 0, 1)), ("xpm", 1, 1, new Monomial(1, 1, 1, 0)),
            ("coherent", 0, 1, new Monomial(0, 2, 1, 0)), ("coherent", 1, 0, new Monomial(2, 0, 0, 1))
        };

        /// <summary>
        /// The Kerr weights of a stack for s and p light together, on <paramref name="omegas"/> (absolute rad/s; values &lt;= 0 get 0), in reflection or
        /// (<paramref name="transmission"/>) in transmission (the reverse problem from the substrate, as <see cref="TransmissionWeights"/>). The drive
        /// pattern is the carrier standing wave; the read-out uses the fields and r or t of every frequency. Depth integrals: Gauss-Legendre (6 points)
        /// on <paramref name="panelsPerHalfPeriod"/> panels per standing-wave half period at the top frequency.
        /// </summary>
        public static JonesWeights JonesWeights(Material incident, Material substrate, IReadOnlyList<FilmLayer> layers, CoatingLaws laws, double thetaRad,
            double omegaC, double[] omegas, bool transmission = false, int panelsPerHalfPeriod = 4)
        {
            int nl = layers.Count;
            var n2 = laws?.N2;
            if (n2 == null || n2.Length != nl) throw new ArgumentException("one n2 per layer is needed");
            double cos0 = Math.Cos(thetaRad), sin0 = Math.Sin(thetaRad), n0c = incident.IndexAt(omegaC);
            var scale = new[] { 1.0, cos0 };                          // tangential amplitude of a unit incident field, s and p
            var rev = new List<FilmLayer>(layers); rev.Reverse();
            var n4 = laws.N4;
            var fR = laws.RamanFraction;
            var sampled = Enumerable.Range(0, nl).Select(l => n2[l] != 0 || (n4 != null && n4[l] != 0)).ToArray();
            double top = omegas.Length == 0 ? omegaC : Math.Max(omegaC, omegas.Max());
            var depths = CoatingDepthFields.Depths(incident, layers, thetaRad, omegaC, top, sampled, panelsPerHalfPeriod, out _);
            double xiOf(double w) => incident.IndexAt(w) * sin0;

            // the drive: the tensor coefficients of every depth from the carrier fields, sorted into the six terms: term i gets T[i][b] acting on U_b
            var sc = new[] { ThinFilmFields.Solve(incident, substrate, layers, omegaC, xiOf(omegaC), false),
                             ThinFilmFields.Solve(incident, substrate, layers, omegaC, xiOf(omegaC), true) };
            var drive = new Complex[depths.Count][][];
            // n4 and delayed Raman: per depth the (term, tensor) contributions; terms are keyed by output, input, monomial and kernel
            var kernels = new List<(Models.IDelayedResponse response, bool anisotropic)>();
            var keys = new List<(int o, int b, Monomial m, int k)>();
            var keyIndex = new Dictionary<(int, int, Monomial, int), int>();
            var film = new List<(int term, Complex[] t)>[depths.Count];
            int Kernel(Models.IDelayedResponse r, bool aniso)
            {
                int i = kernels.FindIndex(x => ReferenceEquals(x.response, r) && x.anisotropic == aniso);
                if (i < 0) { i = kernels.Count; kernels.Add((r, aniso)); }
                return i;
            }
            void AddFilm(int j, PolarisationLaw law, Complex[] us, Complex[] up, double coefficient, int kernel)
            {
                foreach (var (m, tensor) in CoatingTensorExpansion.Expand(law, us, up))
                    for (int o = 0; o < 2; o++)
                        for (int b = 0; b < 2; b++)
                        {
                            // E_rev of output o and U_b have components only in y (s) or x, z (p)
                            var scaled = new Complex[9]; bool any = false;
                            foreach (int r in o == 0 ? new[] { 1 } : new[] { 0, 2 })
                                foreach (int c in b == 0 ? new[] { 1 } : new[] { 0, 2 })
                                {
                                    scaled[3 * r + c] = coefficient * tensor[3 * r + c];
                                    any |= scaled[3 * r + c] != Complex.Zero;
                                }
                            if (!any) continue;
                            var key = (o, b, m, kernel);
                            if (!keyIndex.TryGetValue(key, out int t)) { keyIndex[key] = t = keys.Count; keys.Add(key); }
                            (film[j] ?? (film[j] = new List<(int, Complex[])>())).Add((t, scaled));
                        }
            }
            for (int j = 0; j < depths.Count; j++)
            {
                var (l, y, _, _) = depths[j];
                var us = Field(sc[0].Layers[l], y, scale[0], xiOf(omegaC), false);
                var up = Field(sc[1].Layers[l], y, scale[1], xiOf(omegaC), true);
                var t = new Complex[12][];
                foreach (var (m, tensor) in CoatingTensorExpansion.Expand(CoatingTensorExpansion.Kerr, us, up))
                    for (int b = 0; b < 2; b++)
                    {
                        var full = m.Times(b == 0 ? new Monomial(1, 0, 0, 0) : new Monomial(0, 1, 0, 0));
                        for (int i = 0; i < 6; i++)
                        {
                            if (!JonesTable[i].m.Equals(full)) continue;
                            var acc = t[2 * i + b] ?? (t[2 * i + b] = new Complex[9]);
                            for (int k = 0; k < 9; k++) acc[k] += tensor[k];
                        }
                    }
                drive[j] = t;
                if (n4 != null && n4[l] != 0) AddFilm(j, CoatingFilmLaws.KerrSaturation, us, up, n4[l] * sc[0].Layers[l].N / n0c, -1);
                if (fR != null && fR[l] != 0 && n2[l] != 0)
                {
                    var response = laws.Raman[l];
                    AddFilm(j, CoatingFilmLaws.RamanIsotropic, us, up, n2[l] * fR[l], Kernel(response, false));
                    if (response is Models.IVectorDelayedResponse v && v.AnisotropicFraction > 0)
                        AddFilm(j, CoatingFilmLaws.RamanAnisotropic, us, up, n2[l] * fR[l], Kernel(response, true));
                }
            }
            int nTerms = 6 + keys.Count;

            int invalid = 0;
            var full6 = new Complex[nTerms][];
            for (int i = 0; i < nTerms; i++) full6[i] = new Complex[omegas.Length];
            var carrier = new Complex[nTerms];

            void Evaluate(double w, Complex[] g)
            {
                double xi = xiOf(w), n0 = incident.IndexAt(w);
                if (transmission)
                {
                    var nsw = ThinFilm.ComplexIndex(substrate, w);
                    if (Math.Abs((nsw * ThinFilm.CosTheta(nsw, xi)).Real) < 1e-9) return;   // beyond the critical angle: no transmitted wave
                }
                var sf = new PolSolution[2]; var sr = new PolSolution[2]; var factor = new Complex[2];
                for (int p = 0; p < 2; p++)
                {
                    sf[p] = ThinFilmFields.Solve(incident, substrate, layers, w, xi, p == 1);
                    if (!transmission) factor[p] = sf[p].R == Complex.Zero ? Complex.Zero : 1.0 / (sf[p].R * n0c * n0 * cos0);
                    else
                    {
                        sr[p] = ThinFilmFields.Solve(substrate, incident, rev, w, xi, p == 1);
                        var ns = ThinFilm.ComplexIndex(substrate, w); var cs = ThinFilm.CosTheta(ns, xi);
                        var ss = p == 1 ? cs : Complex.One;
                        factor[p] = sf[p].TTangential == Complex.Zero ? Complex.Zero : ss * ss / (sf[p].TTangential * ns * cs * scale[p] * n0c);
                    }
                }
                var u = new Complex[2][]; var urev = new Complex[2][];
                for (int j = 0; j < depths.Count; j++)
                {
                    var (l, y, wq, _) = depths[j];
                    var t = drive[j];
                    for (int p = 0; p < 2; p++)
                    {
                        var f = sf[p].Layers[l];
                        u[p] = Field(f, y, scale[p], xi, p == 1);
                        if (!transmission) urev[p] = new[] { u[p][0], u[p][1], -u[p][2] };
                        else urev[p] = Field(sr[p].Layers[nl - 1 - l], f.ThicknessM - y, 1.0, xi, p == 1);
                    }
                    var fl = sf[0].Layers[l];
                    var weight = wq * sc[0].Layers[l].N * fl.Nc;
                    // the instantaneous share of n2
                    var pref = weight * n2[l] * (fR == null ? 1.0 : 1.0 - fR[l]);
                    for (int i = 0; i < 6; i++)
                    {
                        var a = urev[JonesTable[i].output];
                        Complex sum = 0;
                        for (int b = 0; b < 2; b++)
                        {
                            var tb = t[2 * i + b];
                            if (tb == null) continue;
                            var v = u[b];
                            for (int r = 0; r < 3; r++) sum += a[r] * (tb[3 * r] * v[0] + tb[3 * r + 1] * v[1] + tb[3 * r + 2] * v[2]);
                        }
                        g[i] += pref * sum;
                    }
                    if (film[j] == null) continue;
                    foreach (var (term, tb) in film[j])
                    {
                        var key = keys[term];
                        var a = urev[key.o]; var v = u[key.b];
                        Complex sum = 0;
                        for (int r = 0; r < 3; r++) sum += a[r] * (tb[3 * r] * v[0] + tb[3 * r + 1] * v[1] + tb[3 * r + 2] * v[2]);
                        g[6 + term] += weight * sum;
                    }
                }
                for (int i = 0; i < 6; i++) g[i] *= factor[JonesTable[i].output];
                for (int i = 6; i < nTerms; i++) g[i] *= factor[keys[i - 6].o];
            }

            Evaluate(omegaC, carrier);
            CoatingLayerModulation.For(CoatingLayerModulation.CallsUserCode(layers), 0, omegas.Length, k =>
            {
                double w = omegas[k];
                if (!(w > 0)) return;
                var g = new Complex[nTerms];
                bool ok = true;
                try { Evaluate(w, g); }
                catch (ArithmeticException) { ok = false; }
                if (ok) foreach (var z in g) if (double.IsNaN(z.Real) || double.IsNaN(z.Imaginary) || double.IsInfinity(z.Real) || double.IsInfinity(z.Imaginary)) ok = false;
                if (!ok) { System.Threading.Interlocked.Increment(ref invalid); return; }
                for (int i = 0; i < nTerms; i++) full6[i][k] = g[i];
            });

            // the coherent coupling carries the phase of the Hermitian part of G at the carrier (the retardance r_p / r_s for |r| = 1)
            var h = (carrier[4] + Complex.Conjugate(carrier[5])) / 2;
            var phase = h == Complex.Zero ? Complex.One : h / Complex.Abs(h);
            var terms = new List<JonesKerrTerm>(6);
            for (int i = 0; i < 6; i++)
            {
                var rot = i == 4 ? Complex.Conjugate(phase) : i == 5 ? phase : Complex.One;
                terms.Add(new JonesKerrTerm
                {
                    Kind = JonesTable[i].kind, Output = JonesTable[i].output, Input = JonesTable[i].input, M = JonesTable[i].m, Full = full6[i],
                    G = full6[i].Select(z => (z * rot).Real).ToArray(), Carrier = carrier[i], CarrierWeight = (carrier[i] * rot).Real
                });
            }
            double non = 0;
            foreach (int i in new[] { 2, 4 })
                if (carrier[i] != Complex.Zero) non = Math.Max(non, Complex.Abs(carrier[i] - Complex.Conjugate(carrier[i + 1])) / Complex.Abs(carrier[i]));
            var extra = new List<CoatingFilmTerm>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                if (!keyIndex.TryGetValue((key.b, key.o, key.m.Conjugate(), key.k), out int partner))
                    throw new InvalidOperationException("film law term " + key.m + " has no adjoint term");
                var c = carrier[6 + i];
                var avg = (c + Complex.Conjugate(carrier[6 + partner])) / 2;
                var ph = partner == i || avg == Complex.Zero ? Complex.One : avg / Complex.Abs(avg);
                extra.Add(new CoatingFilmTerm
                {
                    Output = key.o, Input = key.b, M = key.m, Kernel = key.k, Full = full6[6 + i], Phase = ph, Partner = partner, Carrier = c,
                    G = full6[6 + i].Select(z => (z * Complex.Conjugate(ph)).Real).ToArray(), CarrierWeight = (c * Complex.Conjugate(ph)).Real
                });
            }
            return new JonesWeights
            {
                FilmTerms = extra, Kernels = kernels, Terms = terms, CoherentPhase = phase, NonHermitian = non, ReflectanceS = sc[0].Reflectance, ReflectanceP = sc[1].Reflectance, Invalid = invalid
            };
        }

        /// <summary>(E_x, E_y, E_z) of one layer solution at height y: s: (0, B, 0); p: s0 (B, 0, E_z), E_z from <see cref="ThinFilmFields.LongitudinalE"/>.</summary>
        private static Complex[] Field(LayerField f, double y, double s0, double xi, bool p)
        {
            var (b, c) = f.At(y);
            return p ? new[] { s0 * b, Complex.Zero, s0 * ThinFilmFields.LongitudinalE(c, xi, f.Nc) } : new[] { Complex.Zero, s0 * b, Complex.Zero };
        }
    }

    /// <summary>The thin segment of the Jones weights: state [a_x | a_y] spectra (sqrt(W)), x = s (or p with xIsP), no linear part. CPU only.</summary>
    public sealed class CoatingJonesKerrProblem : IPropagationProblem
    {
        private readonly FrequencyGrid _g;
        private readonly double[][] _w;
        private readonly double[] _carrier;
        private readonly Complex _phase;
        private readonly double _area, _k0;
        private readonly double[] _factor;
        private readonly int _sOff, _pOff;
        private readonly double _carrierSign;
        private readonly List<CoatingFilmTerm> _film;
        private readonly double[][] _filmW;
        private readonly Complex[][] _kernel;

        public int Length => 2 * _g.N;
        public double LengthM { get; }
        public Complex[] LinearRate { get; }
        public double AreaAt(double z) => _area;

        /// <param name="sign">-1: the same segment with -n2 (backward propagation).</param>
        public CoatingJonesKerrProblem(FrequencyGrid grid, JonesWeights weights, double areaM2, double lengthM, bool selfSteepening, double sign, bool xIsP)
        {
            _carrierSign = sign;
            _g = grid; _area = areaM2; LengthM = lengthM; _phase = weights.CoherentPhase;
            _k0 = grid.ReportOmega / PhysicalConstants.SpeedOfLightMPerS;
            _w = weights.Terms.Select(t => t.G.Select(v => sign * v).ToArray()).ToArray();
            _carrier = weights.Terms.Select(t => sign * t.CarrierWeight).ToArray();
            int n = grid.N;
            LinearRate = new Complex[2 * n];
            _sOff = xIsP ? n : 0; _pOff = xIsP ? 0 : n;
            _factor = new double[n];
            for (int i = 0; i < n; i++)
            {
                double w = grid.OmegaAbsolute[i];
                _factor[i] = w <= 0 ? 0 : _k0 / (areaM2 * lengthM) * (selfSteepening ? w / grid.ReportOmega : 1.0);
            }
            _film = weights.FilmTerms;
            _filmW = _film.Select(t => t.G.Select(v => sign * v).ToArray()).ToArray();
            _kernel = new Complex[weights.Kernels.Count][];
            var split = new Dictionary<Models.IDelayedResponse, (Complex[] total, Complex[] aniso)>();
            for (int k = 0; k < _kernel.Length; k++)
            {
                var (r, anisotropic) = weights.Kernels[k];
                if (!split.TryGetValue(r, out var h)) split[r] = h = EnvelopeProblem.RamanKernels(r, grid, true);
                _kernel[k] = anisotropic ? h.aniso : h.aniso == null ? h.total : h.total.Zip(h.aniso, (a, b) => a - b).ToArray();
            }
        }

        /// <summary>a_s^S a_p^P (a_s*)^.. (a_p*)^.. / A^(degree / 2 - 1), convolved with the term's delayed kernel.</summary>
        private Complex[] Multiplier(Complex[][] a, Monomial m, int kernel)
        {
            int n = _g.N;
            double scale = Math.Pow(_area, -((m.S + m.P + m.SConj + m.PConj) / 2 - 1));
            var r = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                Complex v = scale, s = a[0][i], p = a[1][i];
                for (int j = 0; j < m.S; j++) v *= s;
                for (int j = 0; j < m.P; j++) v *= p;
                for (int j = 0; j < m.SConj; j++) v *= Complex.Conjugate(s);
                for (int j = 0; j < m.PConj; j++) v *= Complex.Conjugate(p);
                r[i] = v;
            }
            if (kernel < 0) return r;
            var re = new double[n]; var im = new double[n];
            bool complex = false;
            for (int i = 0; i < n; i++) { re[i] = r[i].Real; im[i] = r[i].Imaginary; complex |= im[i] != 0; }
            re = Convolution.CircularConvolveWithKernelFreq(re, _kernel[kernel], _g.DTime);
            if (complex) im = Convolution.CircularConvolveWithKernelFreq(im, _kernel[kernel], _g.DTime);
            for (int i = 0; i < n; i++) r[i] = new Complex(re[i], complex ? im[i] : 0);
            return r;
        }

        public double Nonlinear(Complex[] state, double z, Complex[] rate)
        {
            int n = _g.N;
            var spec = new[] { new Complex[n], new Complex[n] };
            Array.Copy(state, _sOff, spec[0], 0, n); Array.Copy(state, _pOff, spec[1], 0, n);
            var a = new[] { (Complex[])spec[0].Clone(), (Complex[])spec[1].Clone() };
            SpectralTransform.FreqToTimeInPlace(a[0]); SpectralTransform.FreqToTimeInPlace(a[1]);
            var mu = new Complex[6][];
            for (int i = 0; i < 6; i++) mu[i] = new Complex[n];
            double pmax = 0;
            var pw = new double[n];
            for (int i = 0; i < n; i++)
            {
                double s2 = Sq(a[0][i]), p2 = Sq(a[1][i]);
                pw[i] = s2 + p2; pmax = Math.Max(pmax, pw[i]);
                mu[0][i] = s2; mu[1][i] = p2; mu[2][i] = p2; mu[3][i] = s2;
                mu[4][i] = _phase * a[1][i] * Complex.Conjugate(a[0][i]);
                mu[5][i] = Complex.Conjugate(mu[4][i]);
            }
            var peakT = new double[n];
            var sum = new[] { new Complex[n], new Complex[n] };       // g F[mu a]
            var acc = new[] { new Complex[n], new Complex[n] };       // mu F^-1[g A], in time
            var x = new Complex[n]; var y = new Complex[n];
            var table = new (int output, int input, int partner)[] { (0, 0, 0), (1, 1, 1), (0, 0, 2), (1, 1, 3), (0, 1, 5), (1, 0, 4) };
            for (int t = 0; t < 6; t++)
            {
                var (o, b, partner) = table[t];
                for (int i = 0; i < n; i++)
                {
                    x[i] = mu[t][i] * a[b][i];
                    peakT[i] += _carrier[t] * (Complex.Conjugate(a[o][i]) * x[i]).Real;
                    y[i] = _w[partner][i] * spec[b][i];
                }
                SpectralTransform.FreqToTimeInPlace(y);
                for (int i = 0; i < n; i++) acc[o][i] += mu[t][i] * y[i];
                if (partner >= 4)
                {
                    // the term D that annihilates the field, D = [[|a_p|^2, -a_s a_p*], [-a_p a_s*, |a_s|^2]] (D a = 0), weighted by the coherent weights h:
                    // only F[D F^-1[h a]] survives. y is h_b a_b with b the input of this coherent term: column b of D
                    var other = a[o]; var own = a[b];
                    for (int i = 0; i < n; i++)
                    {
                        acc[b][i] += Sq(other[i]) * y[i];
                        acc[o][i] -= other[i] == Complex.Zero ? Complex.Zero : other[i] * Complex.Conjugate(own[i]) * y[i];
                    }
                }
                SpectralTransform.TimeToFreqInPlace(x);
                for (int i = 0; i < n; i++) sum[o][i] += _w[t][i] * x[i];
            }
            if (_film.Count > 0)
            {
                var made = new Dictionary<(Monomial, int), Complex[]>();
                for (int t = 0; t < _film.Count; t++)
                {
                    var term = _film[t];
                    if (!made.TryGetValue((term.M, term.Kernel), out var m)) made[(term.M, term.Kernel)] = m = Multiplier(a, term.M, term.Kernel);
                    int o = term.Output, b = term.Input;
                    var wb = _filmW[term.Partner];
                    for (int i = 0; i < n; i++)
                    {
                        var factor = term.Phase * m[i];
                        x[i] = factor * a[b][i];
                        peakT[i] += _carrierSign * term.CarrierWeight * (Complex.Conjugate(a[o][i]) * x[i]).Real;
                        y[i] = wb[i] * spec[b][i];
                    }
                    SpectralTransform.FreqToTimeInPlace(y);
                    for (int i = 0; i < n; i++) acc[o][i] += term.Phase * m[i] * y[i];
                    SpectralTransform.TimeToFreqInPlace(x);
                    for (int i = 0; i < n; i++) sum[o][i] += _filmW[t][i] * x[i];
                }
            }
            SpectralTransform.TimeToFreqInPlace(acc[0]); SpectralTransform.TimeToFreqInPlace(acc[1]);
            for (int i = 0; i < n; i++)
            {
                var f = Complex.ImaginaryOne * (0.5 * _factor[i]);
                rate[_sOff + i] = f * (sum[0][i] + acc[0][i]);
                rate[_pOff + i] = f * (sum[1][i] + acc[1][i]);
            }
            double peak = 0;
            for (int i = 0; i < n; i++) if (pw[i] >= 1e-6 * pmax && pw[i] > 0) peak = Math.Max(peak, peakT[i] / pw[i]);
            return _k0 * peak / (_area * LengthM);
        }

        /// <summary>B (rad) of the state in the core's convention: the largest phase Re(a^+ M a) / P at the carrier over the samples above 1e-6 of the
        /// peak power.</summary>
        public double PeakB(Complex[] state) => Nonlinear(state, 0, new Complex[Length]) * LengthM;

        private static double Sq(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;
    }
}
