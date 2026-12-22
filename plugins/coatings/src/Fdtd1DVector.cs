// Fdtd1DVector.cs -- Level 3 of the nonlinear coating at oblique incidence and with s and p light: a vector 1-D carrier-resolved FDTD in (z, t').
//
// A plane wave at a fixed angle depends on x only through t' = t - xi x / c (xi = n0 sin theta0). d/dx = -(xi / c) d/dt' in Maxwell's equations gives an
// exact 1-D problem in (z, t') with real fields. With h = eta0 H, d = D / eps0, the incident side at small z:
//   TE (s: Ey, Hx; G = -eta0 Hx):  dG/dt = -c dEy/dz,   d(dy - xi^2 Ey)/dt = -c dG/dz - Jy / eps0
//   TM (p: Ex, Hy, Ez):            db/dt = -c dEx/dz,   b = h_y + xi Ez,   d(dx)/dt = -c dh_y/dz - Jx / eps0,
//                                  d(c_z)/dt = -Jz / eps0,   c_z = d_z + xi h_y   =>   (eps - xi^2) Ez + P_z = c_z - xi b,   h_y = b - xi Ez
// Ex, Ey and dx, dy sit on the nodes (integer steps); G, b, h_y, Ez and c_z on the cell centres (half steps). Kerr: P = chi3 (E.E) E with all three
// components, chi3 = (4/3) n^2 eps0 c n2. It couples Ex and Ez, which do not share a point: each step iterates Ez of the cells (with Ex, Ey averaged in
// space and time) and Ex, Ey of the nodes (with Ez^2 of the two half cells, extrapolated half a step) until the fields settle. Both waves travel at
// c / sqrt(eps - xi^2), so the cells are c dt / sqrt(eps - xi^2) long in the end media (Courant number 1: exact TF/SF source and Mur boundaries, and an
// interface between two media reflects with the exact Fresnel coefficients) and floor(0.95 ...) of them fill a layer. Carriers: the rate equation of
// Fdtd1D with I_loc = n eps0 c <E.E> over one period and Drude and ionisation currents along E.
// Static layers only: time-dependent layers and populations are refused.
//
// Main classes
//   Fdtd1DVector   static Run(NonlinearProblem, kerr, carriers) -> NonlinearOutput (level3; s and p components, transmitted envelopes, energy balance);
//                  static LinearCheck(NonlinearProblem) -> (omega[], rFdtd[], rTmm[], maxError) of the polarisation in the problem (s when both are).
// Docs: docs/plugins/coatings.md#level-3-at-oblique-incidence.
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
    public static class Fdtd1DVector
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static double Eps0 => PlasmaResponse.RateConstants.Eps0FPerM;

        /// <summary>The FDTD with the requested nonlinear terms; with any of them, also the linear run of the same lattice, the reference of B.</summary>
        public static NonlinearOutput Run(NonlinearProblem pr, bool kerr = true, bool carriers = true)
        {
            var sw = Stopwatch.StartNew();
            var o = Core(pr, kerr, carriers);
            if (kerr || (carriers && pr.Carriers != null))
            {
                var lin = Core(pr, false, false);
                o.Reference = lin.Reflected; o.ReferenceP = lin.ReflectedP;
                o.TransmittedReference = lin.Transmitted; o.TransmittedReferenceP = lin.TransmittedP;
                double phase = 0;
                if (pr.PolS != Complex.Zero) phase = NonlinearProblem.BAtPeak(lin.Reflected, Times(pr.Linear(pr.Incident, false), pr.PolS));
                else phase = NonlinearProblem.BAtPeak(lin.Reflected, Times(pr.Linear(pr.Incident, true), pr.PolP));
                o.Values["linearRunPhaseErrorRad"] = phase;
            }
            else
            {
                o.Reference = o.Reflected; o.ReferenceP = o.ReflectedP;
                o.TransmittedReference = o.Transmitted; o.TransmittedReferenceP = o.TransmittedP;
            }
            o.Seconds = sw.Elapsed.TotalSeconds;
            pr.Finish(o);
            return o;
        }

        private static Complex[] Times(Complex[] a, Complex f) => a.Select(z => z * f).ToArray();

        /// <summary>One run. With one polarisation <c>Reflected</c> is that component; with two, <c>Reflected</c> is s and <c>ReflectedP</c> p.</summary>
        private static NonlinearOutput Core(NonlinearProblem pr, bool kerr, bool carriers)
        {
            if (pr.TimeLayers != null || pr.Populations != null)
                throw new JsonException("Level 3 at oblique incidence or with p light takes static layers and no populations; use Level 2 (coatings.nonlinear_tmm)");
            var st = pr.Stack; double wc = pr.OmegaC; int ppw = pr.PointsPerWavelength;
            double h = pr.LambdaC / ppw, dt = h / C;
            double n0 = st.Incident.IndexAt(wc), nSub = st.Substrate.IndexAt(wc), cos0 = Math.Cos(pr.ThetaRad), xi = n0 * Math.Sin(pr.ThetaRad);
            var car = carriers ? pr.Carriers : null;
            bool te = pr.PolS != Complex.Zero, tm = pr.PolP != Complex.Zero;
            double Q2(double n, string what)
            {
                double v = n * n - xi * xi;
                if (!(v > 1e-9))
                    throw new JsonException(string.Format(CultureInfo.InvariantCulture, "{0}: n0 sin(theta0) = {1:G4} is not below its index {2:G4} (eps - xi^2 <= 0: evanescent); Level 3 needs a propagating wave in every layer and the substrate; use Level 2", what, xi, n));
                return Math.Sqrt(v);
            }
            double q0 = Q2(n0, "the incident medium"), qSub = Q2(nSub, "the substrate");
            // cells
            var dz = new List<double>(); var eps = new List<double>(); var chi = new List<double>(); var isCar = new List<bool>(); var owner = new List<int>();
            const int nA = 4, nS = 4, iT = 2, iR = 1;
            for (int i = 0; i < nA; i++) { dz.Add(h / q0); eps.Add(n0 * n0); chi.Add(0); isCar.Add(false); owner.Add(-1); }
            for (int l = 0; l < st.Layers.Count; l++)
            {
                double n = st.Layers[l].Material.IndexAt(wc), d = st.Layers[l].ThicknessM;
                if (d <= 0) continue;
                double q = Q2(n, "layer " + l);
                int m = (int)Math.Floor(Fdtd1D.MaxLayerCourant * q * d / h + 1e-9);
                if (m < 1) throw new JsonException(string.Format(CultureInfo.InvariantCulture, "FDTD: layer {0} ({1:G3} nm, n = {2:G4}) is optically thinner than one cell (lambda / {3}); raise pointsPerWavelength above {4}", l, d * 1e9, n, ppw, (int)Math.Ceiling(pr.LambdaC / (q * d))));
                double chi3 = kerr ? 4.0 / 3.0 * n * n * Eps0 * C * pr.N2[l] : 0;
                for (int j = 0; j < m; j++) { dz.Add(d / m); eps.Add(n * n); chi.Add(chi3); isCar.Add(car != null && car.Layer[l]); owner.Add(l); }
            }
            for (int i = 0; i < nS; i++) { dz.Add(h / qSub); eps.Add(nSub * nSub); chi.Add(0); isCar.Add(false); owner.Add(-1); }
            int M = dz.Count;
            var epsN = new double[M + 1]; var chiN = new double[M + 1]; var invDz = new double[M + 1]; var fCar = new double[M + 1];
            for (int i = 1; i < M; i++)
            {
                double a = dz[i - 1], b = dz[i], L = a + b;
                epsN[i] = (eps[i - 1] * a + eps[i] * b) / L; chiN[i] = (chi[i - 1] * a + chi[i] * b) / L; invDz[i] = 2 / L;
                fCar[i] = ((isCar[i - 1] ? a : 0) + (isCar[i] ? b : 0)) / L;
            }
            epsN[0] = eps[0]; epsN[M] = eps[M - 1];
            var cH = dz.Select(x => h / x).ToArray();
            var q2 = eps.Select(e => e - xi * xi).ToArray();
            int iX = M - 2;
            var carNodes = Enumerable.Range(1, M - 1).Where(i => fCar[i] > 0).ToArray();
            double nCar = car != null ? st.Layers[Array.IndexOf(car.Layer, true)].Material.IndexAt(wc) : 1;
            bool coupled = tm && chi.Any(x => x != 0);

            // incident tangential fields on the fine lattice
            var g = pr.Grid; int Q = pr.Q, Nf = g.N * Q;
            var fine = new EnvelopeGrid(Nf, dt);
            var Sin = g.Spectrum(pr.Incident); var Sf = new Complex[Nf];
            for (int k = 0; k < g.N; k++) Sf[k < g.N / 2 ? k : Nf - g.N + k] = Sin[k];
            var af = fine.Time(Sf);
            double E0 = Math.Sqrt(2 / (n0 * Eps0 * C));
            var incS = new double[Nf]; var incP = new double[Nf];
            for (int m = 0; m < Nf; m++)
            {
                var carrier = E0 * af[m] * Complex.Exp(-Complex.ImaginaryOne * wc * fine.T[m]);
                incS[m] = (carrier * pr.PolS).Real; incP[m] = cos0 * (carrier * pr.PolP).Real;
            }
            double IncS(int m) => m >= 0 && m < Nf ? incS[m] : 0;
            double IncP(int m) => m >= 0 && m < Nf ? incP[m] : 0;
            int P0 = nA - 1, steps = Nf + 2 * P0 + 1;
            // tangential admittances h / E of the incident medium (and of the substrate for the transmitted flux)
            double yS0 = q0, yP0 = n0 * n0 / q0, ySs = qSub, ySp = nSub * nSub / qSub;

            var Ex = new double[M + 1]; var Ey = new double[M + 1]; var Dx = new double[M + 1]; var Dy = new double[M + 1];
            var G = new double[M]; var B = new double[M]; var H = new double[M]; var Ez = new double[M]; var Cz = new double[M];
            var exOld = new double[M + 1]; var eyOld = new double[M + 1]; var ezOld = new double[M]; var ezBefore = new double[M];
            var exNew = new double[M + 1]; var eyNew = new double[M + 1]; var dxNew = new double[M + 1]; var dyNew = new double[M + 1];
            var Jx = new double[M + 1]; var Jy = new double[M + 1]; var Jz = new double[M]; var curX = new double[M + 1]; var curY = new double[M + 1]; var curZ = new double[M];
            var rho = new double[M + 1]; var alpha = new double[M + 1];
            var ring = new double[carNodes.Length, ppw]; var ringSum = new double[carNodes.Length];
            double nu = car != null && !double.IsInfinity(car.CollisionTimeS) ? 1 / car.CollisionTimeS : 0;
            double wp2PerRho = car != null ? wc * wc / car.Plasma.CriticalDensityM3(wc) : 0;
            double hbar = PlasmaResponse.RateConstants.HbarJS;
            var recS = new double[Nf]; var recP = new double[Nf]; var trS = new double[Nf]; var trP = new double[Nf];
            double fluR = 0, fluT = 0, absorbed = 0, drude = 0, ionE = 0, rhoMax = 0; int iterMax = 1;
            for (int n = 0; n < steps; n++)
            {
                Array.Copy(Ex, exOld, M + 1); Array.Copy(Ey, eyOld, M + 1); Array.Copy(Ez, ezBefore, M); Array.Copy(Ez, ezOld, M);
                int k0 = n - P0 + nA - iT;
                if (te)
                {
                    for (int c = 0; c < M; c++) G[c] -= cH[c] * (Ey[c + 1] - Ey[c]);
                    G[iT - 1] += cH[iT - 1] * IncS(k0);
                }
                if (tm)
                {
                    for (int c = 0; c < M; c++) B[c] -= cH[c] * (Ex[c + 1] - Ex[c]);
                    B[iT - 1] += cH[iT - 1] * IncP(k0);
                }
                if (car != null)
                {
                    foreach (int i in carNodes)
                    {
                        double k = dt * Eps0 * wp2PerRho * rho[i];
                        Jx[i] = ((1 - 0.5 * nu * dt) * Jx[i] + k * Ex[i]) / (1 + 0.5 * nu * dt);
                        Jy[i] = ((1 - 0.5 * nu * dt) * Jy[i] + k * Ey[i]) / (1 + 0.5 * nu * dt);
                        curX[i] = fCar[i] * (Jx[i] + alpha[i] * Ex[i]); curY[i] = fCar[i] * (Jy[i] + alpha[i] * Ey[i]);
                    }
                    if (tm)
                        for (int c = 0; c < M; c++)
                        {
                            if (!isCar[c]) continue;
                            Jz[c] = ((1 - 0.5 * nu * dt) * Jz[c] + dt * Eps0 * wp2PerRho * 0.5 * (rho[c] + rho[c + 1]) * Ez[c]) / (1 + 0.5 * nu * dt);
                            curZ[c] = Jz[c] + 0.5 * (alpha[c] + alpha[c + 1]) * Ez[c];
                            Cz[c] -= dt / Eps0 * curZ[c];
                        }
                }
                Array.Copy(Ex, exNew, M + 1); Array.Copy(Ey, eyNew, M + 1);
                for (int pass = 0; ; pass++)
                {
                    if (tm)
                    {
                        for (int c = 0; c < M; c++)
                        {
                            double rhs = Cz[c] - xi * B[c], e;
                            if (chi[c] != 0)
                            {
                                double ax = 0.25 * (exOld[c] + exOld[c + 1] + exNew[c] + exNew[c + 1]), ay = 0.25 * (eyOld[c] + eyOld[c + 1] + eyNew[c] + eyNew[c + 1]);
                                double ep = q2[c] + chi[c] * (ax * ax + ay * ay);
                                e = Ez[c];
                                for (int it = 0; it < 6; it++)
                                {
                                    double de = (ep * e + chi[c] * e * e * e - rhs) / (ep + 3 * chi[c] * e * e); e -= de;
                                    if (Math.Abs(de) <= 1e-15 * Math.Abs(e)) break;
                                }
                            }
                            else e = rhs / q2[c];
                            Ez[c] = e; H[c] = B[c] - xi * e;
                        }
                    }
                    double change = 0, size = 0;
                    for (int i = 1; i < M; i++)
                    {
                        double dx = 0, dy = 0;
                        if (tm)
                        {
                            dx = Dx[i] - h * invDz[i] * (H[i] - H[i - 1]);
                            if (i == iT) dx += h * invDz[i] * yP0 * IncP(k0 + 1);
                            if (fCar[i] > 0) dx -= dt / Eps0 * curX[i];
                        }
                        if (te)
                        {
                            dy = Dy[i] - h * invDz[i] * (G[i] - G[i - 1]);
                            if (i == iT) dy += h * invDz[i] * yS0 * IncS(k0 + 1);
                            if (fCar[i] > 0) dy -= dt / Eps0 * curY[i];
                        }
                        dxNew[i] = dx; dyNew[i] = dy;
                        double epX = epsN[i], epY = epsN[i] - xi * xi, x, y;
                        if (chiN[i] != 0)
                        {
                            double zz = 0;
                            if (tm)
                            {
                                double za = 1.5 * Ez[i - 1] - 0.5 * ezBefore[i - 1], zb = 1.5 * Ez[i] - 0.5 * ezBefore[i];
                                zz = (chi[i - 1] * dz[i - 1] * za * za + chi[i] * dz[i] * zb * zb) / (dz[i - 1] + dz[i]);
                            }
                            x = exNew[i]; y = eyNew[i];
                            for (int it = 0; it < 8; it++)
                            {
                                double sq = chiN[i] * (x * x + y * y) + zz;
                                double f = (epX + sq) * x - dx, gg = (epY + sq) * y - dy;
                                double a11 = epX + sq + 2 * chiN[i] * x * x, a22 = epY + sq + 2 * chiN[i] * y * y, a12 = 2 * chiN[i] * x * y;
                                double det = a11 * a22 - a12 * a12;
                                double sx = (a22 * f - a12 * gg) / det, sy = (a11 * gg - a12 * f) / det;
                                x -= sx; y -= sy;
                                if (Math.Abs(sx) + Math.Abs(sy) <= 1e-15 * (Math.Abs(x) + Math.Abs(y))) break;
                            }
                        }
                        else { x = dx / epX; y = dy / epY; }
                        change = Math.Max(change, Math.Abs(x - exNew[i])); size = Math.Max(size, Math.Abs(x) + Math.Abs(y));
                        exNew[i] = x; eyNew[i] = y;
                    }
                    iterMax = Math.Max(iterMax, pass + 1);
                    if (!coupled || change <= 1e-12 * size || pass >= 11) break;
                }
                for (int i = 1; i < M; i++)
                {
                    Dx[i] = dxNew[i]; Dy[i] = dyNew[i]; Ex[i] = exNew[i]; Ey[i] = eyNew[i];
                    if (fCar[i] <= 0) continue;
                    absorbed += (curX[i] * 0.5 * (exOld[i] + Ex[i]) + curY[i] * 0.5 * (eyOld[i] + Ey[i])) / invDz[i] * dt;
                    drude += fCar[i] * (Jx[i] * 0.5 * (exOld[i] + Ex[i]) + Jy[i] * 0.5 * (eyOld[i] + Ey[i])) / invDz[i] * dt;
                }
                if (tm && car != null)
                    for (int c = 0; c < M; c++)
                    {
                        if (!isCar[c]) continue;
                        absorbed += curZ[c] * 0.5 * (ezOld[c] + Ez[c]) * dz[c] * dt;
                        drude += Jz[c] * 0.5 * (ezOld[c] + Ez[c]) * dz[c] * dt;
                    }
                Ex[0] = exOld[1]; Ex[M] = exOld[M - 1]; Ey[0] = eyOld[1]; Ey[M] = eyOld[M - 1];   // Mur, Courant number 1 in both end media
                if (car != null)
                    for (int a = 0; a < carNodes.Length; a++)
                    {
                        int i = carNodes[a], slot = n % ppw;
                        double zl = isCar[i - 1] ? Ez[i - 1] : Ez[i], zr = isCar[i] ? Ez[i] : Ez[i - 1];
                        double e2 = Ex[i] * Ex[i] + Ey[i] * Ey[i] + 0.5 * (zl * zl + zr * zr);
                        ringSum[a] += e2 - ring[a, slot]; ring[a, slot] = e2;
                        double iloc = nCar * Eps0 * C * Math.Max(0, ringSum[a]) / ppw;
                        double rate = car.Rate(iloc);
                        rho[i] += rate * dt;
                        ionE += fCar[i] * car.K * hbar * wc * rate * dt / invDz[i];
                        alpha[i] = car.K * hbar * wc * car.SigmaK * car.NeutralDensityM3 * Math.Pow(iloc, car.K - 1) * nCar * Eps0 * C;
                        rhoMax = Math.Max(rhoMax, rho[i]);
                    }
                int mr = n + 1 - 2 * P0;
                if (mr >= 0 && mr < Nf) { recS[mr] = Ey[iR]; recP[mr] = Ex[iR]; }
                int mt = n + 1 - P0 - (iX - iT) - 1;
                if (mt >= 0 && mt < Nf) { trS[mt] = Ey[iX]; trP[mt] = Ex[iX]; }
                fluR += yS0 * Ey[iR] * Ey[iR] + yP0 * Ex[iR] * Ex[iR]; fluT += ySs * Ey[iX] * Ey[iX] + ySp * Ex[iX] * Ex[iX];
            }
            // fluences per area of beam cross-section (the flux through the surface divided by cos theta0)
            double toBeam = Eps0 * C * dt / cos0;
            double fluIn = (yS0 * incS.Sum(x => x * x) + yP0 * incP.Sum(x => x * x)) * toBeam;
            fluR *= toBeam; fluT *= toBeam; absorbed /= cos0; drude /= cos0; ionE /= cos0;

            Complex[] Envelope(double[] rec, double scale)
            {
                var A = new Complex[Nf];
                for (int m = 0; m < Nf; m++) A[m] = 2 / scale * rec[m] * Complex.Exp(Complex.ImaginaryOne * wc * fine.T[m]);
                var SA = fine.Spectrum(A); var Sr = new Complex[g.N];
                for (int k = 0; k < g.N; k++) Sr[k] = SA[k < g.N / 2 ? k : Nf - g.N + k];
                return g.Time(Sr);
            }
            // unit-vector amplitudes: s = Ey, p = Ex over the cosine of the medium it is read in
            double cosSub = qSub / nSub;
            var o = new NonlinearOutput { Level = "level3" };
            if (te) { o.Reflected = Envelope(recS, E0); o.Transmitted = Envelope(trS, E0); }
            if (tm)
            {
                var r = Envelope(recP, E0 * cos0); var t = Envelope(trP, E0 * cosSub);
                if (te) { o.ReflectedP = r; o.TransmittedP = t; } else { o.Reflected = r; o.Transmitted = t; }
            }
            o.Values["cells"] = M; o.Values["steps"] = steps; o.Values["timeStepS"] = dt;
            if (coupled) o.Values["fieldIterationsMax"] = iterMax;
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
                o.Values["drudeAbsorbedFluenceJM2"] = drude;   // the part of the absorbed fluence taken by the Drude current (the rest: the ionisation loss current)
            }
            return o;
        }

        /// <summary>The linear FDTD reflection against the transfer matrix on the band where the incident spectrum exceeds 1e-3 of its peak, for the
        /// polarisation of the problem (s when it has both).</summary>
        public static (double[] omega, Complex[] fdtd, Complex[] tmm, double maxError, NonlinearOutput run) LinearCheck(NonlinearProblem pr)
        {
            var o = Run(pr, kerr: false, carriers: false);
            bool p = pr.PolS == Complex.Zero;
            var g = pr.Grid; var Sin = g.Spectrum(pr.Incident); var Sr = g.Spectrum(o.Reflected);
            var pol = p ? pr.PolP : pr.PolS;
            double mx = Sin.Max(z => z.Magnitude * z.Magnitude);
            var ks = Enumerable.Range(0, g.N).Where(k => Sin[k].Magnitude * Sin[k].Magnitude > 1e-3 * mx).OrderBy(k => g.Omega[k]).ToArray();
            var w = ks.Select(k => pr.OmegaC + g.Omega[k]).ToArray();
            var rf = ks.Select(k => Sr[k] / (Sin[k] * pol)).ToArray();
            var rt = w.Select(x => pr.R(x, p)).ToArray();
            double err = 0; for (int i = 0; i < w.Length; i++) err = Math.Max(err, (rf[i] - rt[i]).Magnitude);
            return (w, rf, rt, err, o);
        }
    }
}
