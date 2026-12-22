// Fdtd1D.cs -- Level 3 of the nonlinear coating (work package K9): a 1-D carrier-resolved FDTD (Yee) of the stack at normal incidence, the validation tool
// for Levels 1 and 2. Slow compared with them, for tests and spot checks.
// Populations (override rule `population`): Core repeats CoreOnce (an outer fixed point over the run); each node holds a state vector driven by its
// period-averaged intensity, dn enters as 2 n Re dn in the permittivity, dk as a conduction current, the work booked at the half step.
//
// Equations (SI, E = E_x, H~ = eta0 H_y, D~ = D / eps0):
//   dH~/dt = -c dE/dz,   dD~/dt = -c dH~/dz - (J + J_ion) / eps0,   D~ = n^2 E + chi3 E^3,   chi3 = (4/3) n^2 eps0 c n2  (so that dn = n2 I, I = (1/2) n eps0 c |E0|^2),
//   dJ/dt = -J / tau_c + eps0 omega_p^2 E,  omega_p^2 = rho e^2 / (eps0 m*) = rho omega_c^2 / rho_c(omega_c)   (Drude; core PlasmaResponse.CriticalDensityM3),
//   d rho/dt = W(I_loc) (rho_n - rho) + avalanche - rho / tau_r (CarrierSpec.NodeStep),  I_loc = n eps0 c <E^2>_period,
//   J_ion = U W (rho_n - rho) / I_loc * n eps0 c E   (<J_ion E> is the ionisation power; U = K hbar omega_c for the multiphoton rate).
// Time-dependent layers (override rules with "layer" that read time; NonlinearProblem.LayerIndexChange): the change Delta n_j(t) + i Delta k_j(t) at the
// carrier from the reference the lattice holds enters as
//   real part, a polarisation term:   D~ = (n^2 + 2 n Re Delta n(t)) E   (the node's permittivity at each step; D~ is continuous when it changes),
//   imaginary part, a conduction term: J = sigma(t) E,  sigma = eps0 omega_c 2 n Im Delta n(t)   (Im eps = sigma / (eps0 omega) at the carrier),
// with exp(-i omega t) a positive imaginary part is absorption; J is centred in time (E at the mean of the old and new value, Crank-Nicolson); the
// absorbed integral J . E dt dz is booked with E at the half step (the mean divided by cos(omega_c dt / 2)) and closes the Poynting budget. The real
// part exchanges energy with the modulation: the field gives (1/2) eps0 d(eps) E^2 per step and volume (D held), booked in energyBalance.
// The change is evaluated once (user code on the calling thread) on the time of each step at the top surface; t_lab = t + arrivalS.
// Lattice: c dt = lambda_c / pointsPerWavelength = h. The incident medium and the substrate have cells of h / n (Courant number 1: exact propagation, an exact
// total-field / scattered-field source and exact first-order Mur boundaries); a layer of optical thickness n d has floor(0.95 n d / h) cells (Courant number <= 0.95,
// every interface on an E node; the node takes the thickness-weighted mean of n^2, chi3 and the carrier fraction of its two half cells). The optical period is
// pointsPerWavelength steps, the envelope step Q steps, so the reflected field is demodulated exactly onto the envelope grid of the other levels.
//
// Main classes
//   Fdtd1D   static Run(NonlinearProblem, kerr, carriers, layerChange = true) -> NonlinearOutput (level3: reflected envelope at the top surface, energy balance, carriers);
//            static LinearCheck(NonlinearProblem) -> (omega[], rFdtd[], rTmm[], maxError) on the band where the incident spectrum exceeds 1e-3 of its peak.
// Docs: docs/plugins/coatings.md#level-3-1-d-nonlinear-fdtd.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public static class Fdtd1D
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static double Eps0 => PlasmaResponse.RateConstants.Eps0FPerM;
        /// <summary>Largest Courant number inside a layer. At exactly 1 the Kerr runs grew without bound after about 1e5 steps (a parametric growth of the
        /// marginally stable Nyquist mode); 0.95 keeps them stable at a dispersion error of (1 - S^2) (k dz)^2 / 24 per cell.</summary>
        public const double MaxLayerCourant = 0.95;

        /// <summary>The FDTD with the requested nonlinear terms; with any of them, also the linear run of the same lattice, which is the reference of B
        /// and of the centroid shift (<c>linearRunPhaseErrorRad</c>: its phase against the transfer matrix at the peak).</summary>
        /// <paramref name="layerChange"/>: the time-dependent layers of the problem (if any) act.
        public static NonlinearOutput Run(NonlinearProblem pr, bool kerr = true, bool carriers = true, bool layerChange = true)
        {
            var sw = Stopwatch.StartNew();
            bool nl = kerr || (carriers && pr.Carriers != null) || (layerChange && (pr.TimeLayers != null || pr.Populations != null));
            var o = Core(pr, kerr, carriers, layerChange);
            if (nl)
            {
                var lin = Core(pr, false, false, false);
                o.Reference = lin.Reflected;
                o.Values["linearRunPhaseErrorRad"] = NonlinearProblem.BAtPeak(lin.Reflected, pr.LinearOutput);
            }
            o.Seconds = sw.Elapsed.TotalSeconds;
            pr.Finish(o);
            return o;
        }

        /// <summary>Most passes of the population fixed point (a full FDTD run each).</summary>
        public const int MaxPopulationPasses = 8;

        /// <summary>What the passes of the population fixed point hand to each other: dn + i dk per population and node on the envelope grid (input of a
        /// run), the local intensity per node on the envelope grid (output of a run) and the node geometry.</summary>
        private sealed class PopulationState
        {
            public Complex[][][] Dn;            // [population][node] (null: no change yet)
            public double[][] Intensity;        // [node][envelope sample], W/m^2 (null for a node outside every population)
            public int[] Nodes; public double[] NodeIndex, WidthM, DepthM; public double[][] Weight;   // geometry, filled by the run
            public double[] AbsorbedBooked;     // per population: the Poynting-budget absorption (J/m^2), filled by the run
        }

        /// <summary>The FDTD with the populations of the layers: the states of a population per node follow the node's period-averaged intensity, which the
        /// population's index change changes; the run is repeated with the changes of the previous run until they settle (one pass when the drive does not
        /// depend on the field).</summary>
        private static NonlinearOutput Core(NonlinearProblem pr, bool kerr, bool carriers, bool layerChange)
        {
            if (!(layerChange && pr.Populations != null)) return CoreOnce(pr, kerr, carriers, layerChange, null);
            var pops = pr.Populations; var g = pr.Grid;
            var ps = new PopulationState { Dn = new Complex[pops.Count][][] };
            NonlinearOutput o = null; int pass = 0; double change = 0; bool settled = false;
            var own = new double[pops.Count];
            while (pass < MaxPopulationPasses)
            {
                o = CoreOnce(pr, kerr, carriers, layerChange, ps);
                pass++;
                foreach (var pop in pops) pop.Response.ResetTally();
                var next = new Complex[pops.Count][][]; double dmax = 0, vmax = 0;
                Array.Clear(own, 0, own.Length);
                var tl = new double[g.N]; for (int k = 0; k < g.N; k++) tl[k] = g.T[k] + pr.ArrivalS;
                for (int q = 0; q < pops.Count; q++)
                {
                    next[q] = new Complex[ps.Nodes.Length][];
                    for (int a = 0; a < ps.Nodes.Length; a++)
                    {
                        double w = ps.Weight[q][a]; if (!(w > 0)) continue;
                        var ctx = new UltrafastEngine.Models.ResponseContext
                        {
                            T = g.T, TLab = tl, TArrival = pr.ArrivalS, Intensity = ps.Intensity[a], InstantIntensity = ps.Intensity[a], Omega0 = pr.OmegaC, N0 = ps.NodeIndex[a],
                            Z = ps.DepthM[a], ElementLength = pr.Stack.Layers.Sum(l => l.ThicknessM), EffectiveAreaM2 = ps.WidthM[a] * w, ElementId = "stack", Signals = pops[q].Response.Signals
                        };
                        var h = pops[q].Response.Histories(ctx);
                        own[q] += h.AbsorbedJPerM3 * ps.WidthM[a] * w;
                        Complex[] d = null;
                        for (int k = 0; k < g.N; k++)
                            if (h.Dn[k] != 0 || h.Dk[k] != 0) { d = d ?? new Complex[g.N]; d[k] = new Complex(h.Dn[k], h.Dk[k]); }
                        next[q][a] = d;
                        var before = ps.Dn[q] != null ? ps.Dn[q][a] : null;
                        for (int k = 0; k < g.N; k++)
                        {
                            var x = d != null ? d[k] : Complex.Zero; var y = before != null ? before[k] : Complex.Zero;
                            dmax = Math.Max(dmax, (x - y).Magnitude); vmax = Math.Max(vmax, x.Magnitude);
                        }
                    }
                }
                change = vmax > 0 ? dmax / vmax : 0;
                ps.Dn = next;
                if (change <= 1e-6) { settled = true; break; }
            }
            // ps.Dn is the converged input of the last run only when settled; otherwise the last run used the one before
            o.Values["populationPasses"] = pass;
            for (int q = 0; q < pops.Count; q++)
            {
                o.Values["populationAbsorbedFluenceJM2." + pops[q].Label] = ps.AbsorbedBooked[q];
                o.Values["populationEstimateFluenceJM2." + pops[q].Label] = own[q];
                var vals = new Dictionary<string, double>(); pops[q].Response.Report(vals); foreach (var kv in vals) o.Values[kv.Key] = kv.Value;
                foreach (var w in pops[q].Response.RunWarnings) if (!pr.Warnings.Contains(w)) pr.Warnings.Add(w);
            }
            o.Values["populationAbsorbedFluenceJM2"] = ps.AbsorbedBooked.Sum();
            if (!settled) pr.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Level 3: the populations did not settle with the field in {0} runs (last relative change {1:G2}); lower the populations' rates or the intensity, or compare with Level 2", pass, change));
            return o;
        }

        private static NonlinearOutput CoreOnce(NonlinearProblem pr, bool kerr, bool carriers, bool layerChange, PopulationState ps)
        {
            if (Math.Abs(pr.ThetaRad) > 1e-12) throw new JsonException("the FDTD (Level 3) is 1-D: normal incidence only (aoiDeg = 0).");
            var st = pr.Stack; double wc = pr.OmegaC; int ppw = pr.PointsPerWavelength;
            double h = pr.LambdaC / ppw, dt = h / C;
            double n0 = st.Incident.IndexAt(wc), nSub = st.Substrate.IndexAt(wc);
            var car = carriers ? pr.Carriers : null;
            // cells
            var dz = new List<double>(); var eps = new List<double>(); var chi = new List<double>(); var isCar = new List<bool>(); var owner = new List<int>();
            const int nA = 4, nS = 4, iT = 2, iR = 1;
            for (int i = 0; i < nA; i++) { dz.Add(h / n0); eps.Add(n0 * n0); chi.Add(0); isCar.Add(false); owner.Add(-1); }
            for (int l = 0; l < st.Layers.Count; l++)
            {
                double n = st.Layers[l].Material.IndexAt(wc), d = st.Layers[l].ThicknessM;
                if (d <= 0) continue;
                int m = (int)Math.Floor(MaxLayerCourant * n * d / h + 1e-9);
                if (m < 1) throw new JsonException(string.Format(CultureInfo.InvariantCulture, "FDTD: layer {0} ({1:G3} nm, n = {2:G4}) is optically thinner than one cell (lambda / {3}); raise pointsPerWavelength above {4}", l, d * 1e9, n, ppw, (int)Math.Ceiling(pr.LambdaC / (n * d))));
                double chi3 = kerr ? 4.0 / 3.0 * n * n * Eps0 * C * pr.N2[l] : 0;
                for (int j = 0; j < m; j++) { dz.Add(d / m); eps.Add(n * n); chi.Add(chi3); isCar.Add(car != null && car.Layer[l]); owner.Add(l); }
            }
            for (int i = 0; i < nS; i++) { dz.Add(h / nSub); eps.Add(nSub * nSub); chi.Add(0); isCar.Add(false); owner.Add(-1); }
            int M = dz.Count;   // cells; nodes 0..M
            var epsN = new double[M + 1]; var chiN = new double[M + 1]; var invDz = new double[M + 1]; var fCar = new double[M + 1];
            for (int i = 1; i < M; i++)
            {
                double a = dz[i - 1], b = dz[i], L = a + b;
                epsN[i] = (eps[i - 1] * a + eps[i] * b) / L; chiN[i] = (chi[i - 1] * a + chi[i] * b) / L; invDz[i] = 2 / L;
                fCar[i] = ((isCar[i - 1] ? a : 0) + (isCar[i] ? b : 0)) / L;
            }
            epsN[0] = eps[0]; epsN[M] = eps[M - 1];
            var cH = dz.Select(x => h / x).ToArray();   // c dt / dz per cell
            int iX = M - 2;                              // transmitted probe (substrate)
            var carNodes = Enumerable.Range(1, M - 1).Where(i => fCar[i] > 0).ToArray();
            var carLayer = carNodes.Select(i => isCar[i] ? owner[i] : owner[i - 1]).ToArray();
            double nCar = car != null ? st.Layers[Array.IndexOf(car.Layer, true)].Material.IndexAt(wc) : 1;

            // incident envelope on the fine lattice (band-limited interpolation of the envelope grid)
            var g = pr.Grid; int Q = pr.Q, Nf = g.N * Q;
            var fine = new EnvelopeGrid(Nf, dt);
            var Sin = g.Spectrum(pr.Incident); var Sf = new Complex[Nf];
            for (int k = 0; k < g.N; k++) Sf[k < g.N / 2 ? k : Nf - g.N + k] = Sin[k];
            var af = fine.Time(Sf);
            double E0 = Math.Sqrt(2 / (n0 * Eps0 * C));
            var einc = new double[Nf];
            for (int m = 0; m < Nf; m++) einc[m] = (E0 * af[m] * Complex.Exp(-Complex.ImaginaryOne * wc * fine.T[m])).Real;
            double Inc(int m) => m >= 0 && m < Nf ? einc[m] : 0;
            int P0 = nA - 1, steps = Nf + 2 * P0 + 1;

            // time-dependent layers: per layer and step, 2 n Re Delta n (permittivity) and a = dt sigma / (2 eps0) = dt omega_c n Im Delta n (conduction),
            // at the time of the step at the top surface (node iT holds incident sample n - iT + 2 at step n, the surface is nA - iT cells further: t = T0 + (n + 2 - nA) dt)
            double[][] tvEps = null, tvA = null; int[] tvNodes = null;
            if (layerChange && pr.TimeLayers != null)
            {
                var tStep = new double[steps];
                for (int n = 0; n < steps; n++) tStep[n] = fine.T0 + (n + 2 - nA) * dt;
                var dn = pr.LayerIndexChange(tStep);   // user code: once, here
                if (dn != null)
                {
                    tvEps = new double[dn.Length][]; tvA = new double[dn.Length][];
                    for (int l = 0; l < dn.Length; l++)
                    {
                        if (dn[l] == null) continue;
                        double nl = st.Layers[l].Material.IndexAt(wc);
                        tvEps[l] = new double[steps]; tvA[l] = new double[steps];
                        for (int n = 0; n < steps; n++) { tvEps[l][n] = 2 * nl * dn[l][n].Real; tvA[l][n] = dt * wc * nl * dn[l][n].Imaginary; }
                    }
                    tvNodes = Enumerable.Range(1, M - 1).Where(i => (owner[i - 1] >= 0 && tvEps[owner[i - 1]] != null) || (owner[i] >= 0 && tvEps[owner[i]] != null)).ToArray();
                }
            }
            // populations of the layers: nodes whose half cells lie in a population's layers, the node's weight in each, the drive recorded per node
            int nPop = ps != null ? pr.Populations.Count : 0;
            double[][] popW = null, nodeAp = null; double[] absorbedPop = null; int[] popNodes = null; double[] popN = null, popRingSum = null;
            double[,] popRing = null; double[][] popRec = null; double[] popKf = null; int[] popK = null;
            if (nPop > 0)
            {
                popW = new double[nPop][]; nodeAp = new double[nPop][]; absorbedPop = new double[nPop];
                var list = new List<int>(); popN = new double[M + 1];
                for (int q = 0; q < nPop; q++)
                {
                    popW[q] = new double[M + 1]; nodeAp[q] = new double[M + 1]; var lay = pr.Populations[q].Layers;
                    for (int i = 1; i < M; i++)
                    {
                        double a = dz[i - 1], b = dz[i], L = a + b;
                        double wa = owner[i - 1] >= 0 && lay[owner[i - 1]] ? a : 0, wb = owner[i] >= 0 && lay[owner[i]] ? b : 0;
                        if (wa + wb > 0)
                        {
                            popW[q][i] = (wa + wb) / L;
                            if (!list.Contains(i)) list.Add(i);
                            popN[i] = wb > 0 ? st.Layers[owner[i]].Material.IndexAt(wc) : st.Layers[owner[i - 1]].Material.IndexAt(wc);
                        }
                    }
                }
                list.Sort(); popNodes = list.ToArray();
                // tvNodes: the nodes whose permittivity or conduction changes in time, now with the populations' nodes
                var union = new SortedSet<int>(tvNodes ?? new int[0]); foreach (int i in popNodes) union.Add(i);
                tvNodes = union.ToArray();
                popRec = new double[popNodes.Length][]; for (int a = 0; a < popNodes.Length; a++) popRec[a] = new double[pr.Grid.N];
                popRing = new double[popNodes.Length, ppw]; popRingSum = new double[popNodes.Length];
                // the envelope sample k is step n = nA - 2 + k Q (t = g.T[k] at the top surface); the step n lies between samples at x = (n + 2 - nA) / Q
                popK = new int[steps]; popKf = new double[steps];
                double x0 = (fine.T0 - pr.Grid.T[0]) / pr.Grid.Dt;
                for (int n = 0; n < steps; n++)
                {
                    double x = Math.Min(Math.Max((n + 2 - nA) / (double)Q + x0, 0), pr.Grid.N - 1);
                    int k = Math.Min((int)Math.Floor(x), pr.Grid.N - 2); popK[n] = Math.Max(k, 0); popKf[n] = x - popK[n];
                }
                // geometry for the caller
                ps.Nodes = popNodes; ps.NodeIndex = popNodes.Select(i => popN[i]).ToArray(); ps.WidthM = popNodes.Select(i => 1 / invDz[i]).ToArray();
                var zAt = new double[M + 1]; for (int i = 1; i <= M; i++) zAt[i] = zAt[i - 1] + dz[i - 1];
                ps.DepthM = popNodes.Select(i => Math.Max(0, zAt[i] - zAt[nA])).ToArray();
                ps.Weight = new double[nPop][]; for (int q = 0; q < nPop; q++) ps.Weight[q] = popNodes.Select(i => popW[q][i]).ToArray();
                ps.Intensity = popRec;
            }
            // per node: the thickness-weighted change of its two half cells at the current step
            var nodeEps = new double[M + 1]; var nodeA = new double[M + 1]; var nodeEpsPrev = new double[M + 1];
            double work = 0, absorbedLayers = 0;
            // the time-centred mean (E^n + E^(n+1)) / 2 of a carrier is cos(omega_c dt / 2) times its value at the half step: the absorbed integral of the
            // conduction current is booked with 1 / cos^2 (without it the Poynting budget exceeds it by tan^2(omega_c dt / 2), 1.07e-3 at 96 points per wavelength)
            double invCos2 = 1 / (Math.Cos(0.5 * wc * dt) * Math.Cos(0.5 * wc * dt));

            var E = new double[M + 1]; var D = new double[M + 1]; var H = new double[M];
            var J = new double[M + 1]; var rho = new double[M + 1]; var alpha = new double[M + 1];
            var ring = new double[carNodes.Length, ppw]; var ringSum = new double[carNodes.Length];
            double nu = car != null && !double.IsInfinity(car.CollisionTimeS) ? 1 / car.CollisionTimeS : 0;
            double wp2PerRho = car != null ? wc * wc / car.Plasma.CriticalDensityM3(wc) : 0;
            var recR = new double[Nf];
            double fluR = 0, fluT = 0, absorbed = 0, ionE = 0, rhoMax = 0;
            for (int n = 0; n < steps; n++)
            {
                double e1Old = E[1], eMOld = E[M - 1];
                if (tvNodes != null)
                    foreach (int i in tvNodes)
                    {
                        double a = dz[i - 1], b = dz[i], L = a + b, ve = 0, va = 0;
                        int la = owner[i - 1], lb = owner[i];
                        if (tvEps != null && la >= 0 && tvEps[la] != null) { ve += tvEps[la][n] * a / L; va += tvA[la][n] * a / L; }
                        if (tvEps != null && lb >= 0 && tvEps[lb] != null) { ve += tvEps[lb][n] * b / L; va += tvA[lb][n] * b / L; }
                        for (int q = 0; q < nPop; q++)
                        {
                            nodeAp[q][i] = 0;
                            var dnq = ps.Dn[q];
                            if (popW[q][i] == 0 || dnq == null) continue;
                            int a2 = Array.BinarySearch(popNodes, i); var dd2 = dnq[a2];
                            if (dd2 == null) continue;
                            var dnv = dd2[popK[n]] * (1 - popKf[n]) + dd2[popK[n] + 1] * popKf[n];
                            ve += popW[q][i] * 2 * popN[i] * dnv.Real;
                            double ap = popW[q][i] * dt * wc * popN[i] * dnv.Imaginary;
                            va += ap; nodeAp[q][i] = ap;
                        }
                        nodeEpsPrev[i] = nodeEps[i]; nodeEps[i] = ve; nodeA[i] = va;
                    }
                for (int c = 0; c < M; c++) H[c] -= cH[c] * (E[c + 1] - E[c]);
                H[iT - 1] += cH[iT - 1] * Inc(n - P0 + nA - iT);            // TF/SF: E at node iT is total
                if (car != null)
                    foreach (int i in carNodes)
                        J[i] = ((1 - 0.5 * nu * dt) * J[i] + dt * Eps0 * wp2PerRho * rho[i] * E[i]) / (1 + 0.5 * nu * dt);
                for (int i = 1; i < M; i++)
                {
                    double old = E[i];
                    double dd = D[i] - h * invDz[i] * (H[i] - H[i - 1]);
                    if (i == iT) dd += h * invDz[i] * n0 * Inc(n - P0 + nA - iT + 1);   // TF/SF: H left of node iT is scattered
                    double cur = 0;
                    if (fCar[i] > 0) { cur = fCar[i] * (J[i] + alpha[i] * old); dd -= dt / Eps0 * cur; }
                    // time-dependent layer: permittivity epsN + nodeEps, conduction a (old + e) taken from D (centred in time)
                    double ep = epsN[i], ac = 0;
                    if (tvNodes != null && (nodeEps[i] != 0 || nodeA[i] != 0 || nodeEpsPrev[i] != 0))
                    {
                        ep += nodeEps[i]; ac = nodeA[i];
                        work += 0.5 * Eps0 * (nodeEps[i] - nodeEpsPrev[i]) * old * old / invDz[i];   // energy given to the modulation (D held)
                    }
                    double rhs = dd - ac * old, epA = ep + ac;
                    double e;
                    if (chiN[i] != 0)
                    {
                        e = old;
                        for (int it = 0; it < 6; it++)
                        {
                            double f = epA * e + chiN[i] * e * e * e - rhs, fp = epA + 3 * chiN[i] * e * e;
                            double de = f / fp; e -= de;
                            if (Math.Abs(de) <= 1e-15 * Math.Abs(e)) break;
                        }
                    }
                    else e = rhs / epA;
                    D[i] = ac != 0 ? dd - ac * (old + e) : dd;
                    E[i] = e;
                    if (cur != 0) absorbed += cur * 0.5 * (old + e) * (1 / invDz[i]) * dt;
                    if (ac != 0)
                    {
                        double em = 0.5 * (old + e); absorbedLayers += 2 * Eps0 * ac * em * em / invDz[i] * invCos2;
                        for (int q = 0; q < nPop; q++) if (nodeAp[q][i] != 0) absorbedPop[q] += 2 * Eps0 * nodeAp[q][i] * em * em / invDz[i] * invCos2;
                    }
                }
                E[0] = e1Old; E[M] = eMOld;                                  // Mur, Courant number 1 in both end media
                if (car != null)
                {
                    for (int q = 0; q < carNodes.Length; q++)
                    {
                        int i = carNodes[q], slot = n % ppw;
                        double e2 = E[i] * E[i];
                        ringSum[q] += e2 - ring[q, slot]; ring[q, slot] = e2;
                        // the carrier layer's index also at an interface node (E is continuous there; fCar weights the current); the trailing one-period
                        // average lags the intensity by half a period
                        double iloc = nCar * Eps0 * C * Math.Max(0, ringSum[q]) / ppw;
                        var (next, made, loss) = car.NodeStep(carLayer[q], rho[i], iloc, dt);
                        rho[i] = next;
                        ionE += fCar[i] * car.LayerRate[carLayer[q]].EnergyJ * made * (1 / invDz[i]);
                        alpha[i] = iloc > 0 ? loss / iloc * nCar * Eps0 * C : 0;
                        rhoMax = Math.Max(rhoMax, rho[i]);
                    }
                }
                if (nPop > 0)
                {
                    // the period-averaged intensity of each population node (the trailing mean lags by half a period), recorded on the envelope grid
                    int slot = n % ppw, kk = n - (nA - 2);
                    for (int a = 0; a < popNodes.Length; a++)
                    {
                        double e2 = E[popNodes[a]] * E[popNodes[a]];
                        popRingSum[a] += e2 - popRing[a, slot]; popRing[a, slot] = e2;
                        if (kk >= 0 && kk % Q == 0 && kk / Q < popRec[a].Length)
                            popRec[a][kk / Q] = popN[popNodes[a]] * Eps0 * C * Math.Max(0, popRingSum[a]) / ppw;
                    }
                }
                int mr = n + 1 - 2 * P0;
                if (mr >= 0 && mr < Nf) recR[mr] = E[iR];
                fluR += E[iR] * E[iR]; fluT += E[iX] * E[iX];
            }
            double fluIn = n0 * Eps0 * C * einc.Sum(x => x * x) * dt;
            fluR *= n0 * Eps0 * C * dt; fluT *= nSub * Eps0 * C * dt;

            // demodulate the reflected field at the top surface onto the envelope grid
            var A = new Complex[Nf];
            for (int m = 0; m < Nf; m++) A[m] = 2 / E0 * recR[m] * Complex.Exp(Complex.ImaginaryOne * wc * fine.T[m]);
            var SA = fine.Spectrum(A); var Sr = new Complex[g.N];
            for (int k = 0; k < g.N; k++) Sr[k] = SA[k < g.N / 2 ? k : Nf - g.N + k];
            var o = new NonlinearOutput { Level = "level3", Reflected = g.Time(Sr) };
            o.Values["cells"] = M; o.Values["steps"] = steps; o.Values["timeStepS"] = dt;
            absorbed += absorbedLayers;
            o.Values["incidentFluenceJM2"] = fluIn; o.Values["reflectedFluenceJM2"] = fluR; o.Values["transmittedFluenceJM2"] = fluT; o.Values["absorbedFluenceJM2"] = absorbed;
            o.Values["energyBalance"] = (fluR + fluT + absorbed + work) / fluIn - 1;
            o.AbsorbedFraction = absorbed / fluIn;
            if (ps != null) ps.AbsorbedBooked = absorbedPop;
            if (tvNodes != null)
            {
                o.Values["layerModulationAbsorbedFluenceJM2"] = absorbedLayers;
                o.Values["layerModulationWorkFluenceJM2"] = work;
                o.Values["timeVaryingNodes"] = tvNodes.Length;
            }
            if (car != null)
            {
                double num = 0, den = 0;
                foreach (int i in carNodes) { num += fCar[i] * rho[i] / invDz[i]; den += fCar[i] / invDz[i]; }
                o.Values["meanCarrierDensityM3"] = num / den;
                o.Values["peakCarrierDensityM3"] = rhoMax;
                o.Values["ionisationFluenceJM2"] = ionE;
            }
            return o;
        }

        /// <summary>The linear FDTD reflection against the transfer matrix: r_FDTD(omega) = S_reflected / S_incident on the band where |S_incident|^2 exceeds
        /// 1e-3 of its peak; returns the frequencies (absolute, rad/s), both r and the largest |r_FDTD - r_TMM|.</summary>
        public static (double[] omega, Complex[] fdtd, Complex[] tmm, double maxError, NonlinearOutput run) LinearCheck(NonlinearProblem pr)
        {
            var o = Run(pr, kerr: false, carriers: false);
            var g = pr.Grid; var Sin = g.Spectrum(pr.Incident); var Sr = g.Spectrum(o.Reflected);
            double mx = Sin.Max(z => z.Magnitude * z.Magnitude);
            var ks = Enumerable.Range(0, g.N).Where(k => Sin[k].Magnitude * Sin[k].Magnitude > 1e-3 * mx).OrderBy(k => g.Omega[k]).ToArray();
            var w = ks.Select(k => pr.OmegaC + g.Omega[k]).ToArray();
            var rf = ks.Select(k => Sr[k] / Sin[k]).ToArray();
            var rt = w.Select(x => pr.R(x)).ToArray();
            double err = 0; for (int i = 0; i < w.Length; i++) err = Math.Max(err, (rf[i] - rt[i]).Magnitude);
            return (w, rf, rt, err, o);
        }
    }
}
