// Fdtd1D.cs -- Level 3 of the nonlinear coating (work package K9): a 1-D carrier-resolved FDTD (Yee) of the stack at normal incidence, the validation tool
// for Levels 1 and 2. Slow compared with them, for tests and spot checks.
//
// Equations (SI, E = E_x, H~ = eta0 H_y, D~ = D / eps0):
//   dH~/dt = -c dE/dz,   dD~/dt = -c dH~/dz - (J + J_ion) / eps0,   D~ = n^2 E + chi3 E^3,   chi3 = (4/3) n^2 eps0 c n2  (so that dn = n2 I, I = (1/2) n eps0 c |E0|^2),
//   dJ/dt = -J / tau_c + eps0 omega_p^2 E,  omega_p^2 = rho e^2 / (eps0 m*) = rho omega_c^2 / rho_c(omega_c)   (Drude; core PlasmaResponse.CriticalDensityM3),
//   d rho/dt = sigma_K rho_n I_loc^K,  I_loc = n eps0 c <E^2>_period,   J_ion = K hbar omega_c sigma_K rho_n I_loc^(K-1) n eps0 c E   (<J_ion E> = K hbar omega_c d rho/dt).
// Lattice: c dt = lambda_c / pointsPerWavelength = h. The incident medium and the substrate have cells of h / n (Courant number 1: exact propagation, an exact
// total-field / scattered-field source and exact first-order Mur boundaries); a layer of optical thickness n d has floor(0.95 n d / h) cells (Courant number <= 0.95,
// every interface on an E node; the node takes the thickness-weighted mean of n^2, chi3 and the carrier fraction of its two half cells). The optical period is
// pointsPerWavelength steps, the envelope step Q steps, so the reflected field is demodulated exactly onto the envelope grid of the other levels.
//
// Main classes
//   Fdtd1D   static Run(NonlinearProblem, kerr, carriers) -> NonlinearOutput (level3: reflected envelope at the top surface, energy balance, carriers);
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
        public static NonlinearOutput Run(NonlinearProblem pr, bool kerr = true, bool carriers = true)
        {
            var sw = Stopwatch.StartNew();
            bool nl = kerr || (carriers && pr.Carriers != null);
            var o = Core(pr, kerr, carriers);
            if (nl)
            {
                var lin = Core(pr, false, false);
                o.Reference = lin.Reflected;
                o.Values["linearRunPhaseErrorRad"] = NonlinearProblem.BAtPeak(lin.Reflected, pr.LinearOutput);
            }
            o.Seconds = sw.Elapsed.TotalSeconds;
            pr.Finish(o);
            return o;
        }

        private static NonlinearOutput Core(NonlinearProblem pr, bool kerr, bool carriers)
        {
            if (Math.Abs(pr.ThetaRad) > 1e-12) throw new JsonException("the FDTD (Level 3) is 1-D: normal incidence only (aoiDeg = 0).");
            var st = pr.Stack; double wc = pr.OmegaC; int ppw = pr.PointsPerWavelength;
            double h = pr.LambdaC / ppw, dt = h / C;
            double n0 = st.Incident.IndexAt(wc), nSub = st.Substrate.IndexAt(wc);
            var car = carriers ? pr.Carriers : null;
            // cells
            var dz = new List<double>(); var eps = new List<double>(); var chi = new List<double>(); var isCar = new List<bool>();
            const int nA = 4, nS = 4, iT = 2, iR = 1;
            for (int i = 0; i < nA; i++) { dz.Add(h / n0); eps.Add(n0 * n0); chi.Add(0); isCar.Add(false); }
            for (int l = 0; l < st.Layers.Count; l++)
            {
                double n = st.Layers[l].Material.IndexAt(wc), d = st.Layers[l].ThicknessM;
                if (d <= 0) continue;
                int m = (int)Math.Floor(MaxLayerCourant * n * d / h + 1e-9);
                if (m < 1) throw new JsonException(string.Format(CultureInfo.InvariantCulture, "FDTD: layer {0} ({1:G3} nm, n = {2:G4}) is optically thinner than one cell (lambda / {3}); raise pointsPerWavelength above {4}", l, d * 1e9, n, ppw, (int)Math.Ceiling(pr.LambdaC / (n * d))));
                double chi3 = kerr ? 4.0 / 3.0 * n * n * Eps0 * C * pr.N2[l] : 0;
                for (int j = 0; j < m; j++) { dz.Add(d / m); eps.Add(n * n); chi.Add(chi3); isCar.Add(car != null && car.Layer[l]); }
            }
            for (int i = 0; i < nS; i++) { dz.Add(h / nSub); eps.Add(nSub * nSub); chi.Add(0); isCar.Add(false); }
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

            var E = new double[M + 1]; var D = new double[M + 1]; var H = new double[M];
            var J = new double[M + 1]; var rho = new double[M + 1]; var alpha = new double[M + 1];
            var ring = new double[carNodes.Length, ppw]; var ringSum = new double[carNodes.Length];
            double nu = car != null && !double.IsInfinity(car.CollisionTimeS) ? 1 / car.CollisionTimeS : 0;
            double wp2PerRho = car != null ? wc * wc / car.Plasma.CriticalDensityM3(wc) : 0;
            double hbar = PlasmaResponse.RateConstants.HbarJS;
            int P0 = nA - 1, steps = Nf + 2 * P0 + 1;
            var recR = new double[Nf];
            double fluR = 0, fluT = 0, absorbed = 0, ionE = 0, rhoMax = 0;
            for (int n = 0; n < steps; n++)
            {
                double e1Old = E[1], eMOld = E[M - 1];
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
                    D[i] = dd;
                    double e;
                    if (chiN[i] != 0)
                    {
                        e = old;
                        for (int it = 0; it < 6; it++)
                        {
                            double f = epsN[i] * e + chiN[i] * e * e * e - dd, fp = epsN[i] + 3 * chiN[i] * e * e;
                            double de = f / fp; e -= de;
                            if (Math.Abs(de) <= 1e-15 * Math.Abs(e)) break;
                        }
                    }
                    else e = dd / epsN[i];
                    E[i] = e;
                    if (cur != 0) absorbed += cur * 0.5 * (old + e) * (1 / invDz[i]) * dt;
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
                        double rate = car.Rate(iloc);
                        rho[i] += rate * dt;
                        ionE += fCar[i] * car.K * hbar * wc * rate * dt * (1 / invDz[i]);
                        alpha[i] = car.K * hbar * wc * car.SigmaK * car.NeutralDensityM3 * Math.Pow(iloc, car.K - 1) * nCar * Eps0 * C;
                        rhoMax = Math.Max(rhoMax, rho[i]);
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
            o.Values["incidentFluenceJM2"] = fluIn; o.Values["reflectedFluenceJM2"] = fluR; o.Values["transmittedFluenceJM2"] = fluT; o.Values["absorbedFluenceJM2"] = absorbed;
            o.Values["energyBalance"] = (fluR + fluT + absorbed) / fluIn - 1;
            o.AbsorbedFraction = absorbed / fluIn;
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
