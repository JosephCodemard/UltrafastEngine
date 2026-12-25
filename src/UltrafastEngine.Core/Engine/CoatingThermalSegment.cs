// CoatingThermalSegment.cs -- the static heating of a mirror in a run (coating.nonlinear.thermal). From the pulse that arrives: the absorbed average
// power (repRateHz x linear absorptance x pulse energy, plus extraAbsorbedPowerW), the surface temperature rise dT0 on the axis, the series rise of each film
// above the substrate, the change of r(omega) with each layer's index at dT0 + its film rise (dn/dT, applied as the ratio of the two transfer matrices before the surface's own reflection) and the
// thermoelastic bulge of the substrate, a convex mirror of radius R near the axis. On an exact carried profile the radial part of both goes onto the
// profile as thin phase screens (substrate rise: e^-x I0(x), film rise: e^-2x, x = r^2 / w^2). Formulae: Physics/CoatingThermal.cs.
//   CoatingThermalSegment.Run(PulseField p, double[] basis, double beamRadiusM, CoreSegmentHost host, out double bulgeRadiusM) : PulseField
using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Engine
{
    public sealed class CoatingThermalSegment
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        public FilmStack Stack { get; set; }
        public CoatingThermalData Data { get; set; }
        /// <summary>Angle of incidence (rad) in the incident medium, at the carrier.</summary>
        public double ThetaRad { get; set; }
        public double ExtraAbsorbedPowerW { get; set; }
        public bool Bulge { get; set; }

        public PulseField Run(PulseField p, double[] basis, double beamRadiusM, CoreSegmentHost host, out double bulgeRadiusM)
        {
            bulgeRadiusM = double.NaN;
            if (!(p.RepRateHz > 0))
                throw new ModelException("Element '" + host.ElementId + "': coating.nonlinear.thermal needs the pulse's repRateHz (the average power sets the temperature)");
            var g = p.Grid; int n = g.N, nl = Stack.Layers.Count;
            double b11 = basis[0], b12 = basis[1], b21 = basis[2], b22 = basis[3];
            var es = new Complex[n]; var ep = new Complex[n];
            double ws = 0, wp = 0;
            var layerAbsorbed = new double[nl];
            for (int i = 0; i < n; i++)
            {
                es[i] = b11 * p.Ax[i] + b12 * p.Ay[i]; ep[i] = b21 * p.Ax[i] + b22 * p.Ay[i];
                double w = g.OmegaAbsolute[i];
                double s2 = es[i].Real * es[i].Real + es[i].Imaginary * es[i].Imaginary, p2 = ep[i].Real * ep[i].Real + ep[i].Imaginary * ep[i].Imaginary;
                ws += s2; wp += p2;
                if (w <= 0 || s2 + p2 == 0) continue;
                double xi = Stack.Incident.IndexAt(w) * Math.Sin(ThetaRad);
                if (s2 > 0) { var a = CoatingThermal.LayerAbsorption(Stack, w, xi, false); for (int l = 0; l < nl; l++) layerAbsorbed[l] += s2 * a[l]; }
                if (p2 > 0) { var a = CoatingThermal.LayerAbsorption(Stack, w, xi, true); for (int l = 0; l < nl; l++) layerAbsorbed[l] += p2 * a[l]; }
            }
            var layerPower = layerAbsorbed.Select(x => x * g.DTime / n * p.RepRateHz).ToArray();
            double power = layerPower.Sum() + ExtraAbsorbedPowerW;
            if (!(power > 0))
            {
                host.Notes.Add(host.Label("thermal") + ": no absorbed power (the layers do not absorb; give their k, or extraAbsorbedPowerW)");
                return p;
            }
            double wb = beamRadiusM, kappa = Data.SubstrateConductivityWPerMK;
            double dT0 = CoatingThermal.SurfaceRiseK(power, kappa, wb);
            // the index change of each layer: from the substrate surface (radial shape e^-x I0(x)) and from the films below and itself (e^-2x)
            var filmRise = Data.FilmRiseK(Stack, layerPower, ExtraAbsorbedPowerW, wb);
            var dnSub = new double[nl]; var dnFilm = new double[nl]; var dn = new double[nl];
            for (int l = 0; l < nl; l++)
            {
                double dndt = double.IsNaN(Data.DnDTPerK[l]) ? 0 : Data.DnDTPerK[l];
                dnSub[l] = dndt * dT0; dnFilm[l] = dndt * filmRise[l]; dn[l] = dnSub[l] + dnFilm[l];
            }
            var shifted = CoatingThermal.Shifted(Stack, dn);
            bool anyDn = dn.Any(x => x != 0);
            host.AddValue("thermalAbsorbedPowerW", power);
            host.AddValue("thermalTemperatureRiseK", dT0 + Data.FilmResistance(Stack) * 2 * power / (Math.PI * wb * wb));

            var ax = (Complex[])p.Ax.Clone(); var ay = (Complex[])p.Ay.Clone();
            if (anyDn)
                for (int i = 0; i < n; i++)
                {
                    double w = g.OmegaAbsolute[i];
                    if (w <= 0 || (es[i] == Complex.Zero && ep[i] == Complex.Zero)) continue;
                    Complex n0 = ThinFilm.ComplexIndex(Stack.Incident, w), ns = ThinFilm.ComplexIndex(Stack.Substrate, w);
                    var a = ThinFilm.Evaluate(w, ThetaRad, n0, ns, Stack.Layers);
                    var b = ThinFilm.Evaluate(w, ThetaRad, n0, ns, shifted);
                    var s = a.Rs.Magnitude > 1e-6 ? es[i] * (b.Rs / a.Rs) : es[i];
                    var q = a.Rp.Magnitude > 1e-6 ? ep[i] * (b.Rp / a.Rp) : ep[i];
                    ax[i] = b11 * s + b21 * q; ay[i] = b12 * s + b22 * q;
                }

            // the phase of the reflection per unit frequency change with the index change: sum dn_l L_l, L_l the Level 1 effective path at the carrier
            double wc = g.CarrierOmega, pathSub = 0, pathFilm = 0;
            if (anyDn)
            {
                var zero = new double[nl];
                double total = ws + wp;
                for (int pol = 0; pol < 2; pol++)
                {
                    double share = total > 0 ? (pol == 0 ? ws : wp) / total : 0;
                    if (share < 1e-12) continue;
                    var weights = CoatingNonlinearity.Weights(Stack.Incident, Stack.Substrate, Stack.Layers, zero, ThetaRad, pol == 1, wc, new[] { wc }, null, 1);
                    for (int l = 0; l < nl; l++) { pathSub += share * dnSub[l] * weights.LayerPathM[l]; pathFilm += share * dnFilm[l] * weights.LayerPathM[l]; }
                }
                // near the axis phi(r) - phi(0) = -(phi_sub + 2 phi_film) r^2 / w^2
                double phi0 = wc / C * (pathSub + 2 * pathFilm);
                double k = Stack.Incident.IndexAt(wc) * wc / C;
                if (phi0 != 0) host.AddValue("thermalLensFocalLengthM", k * wb * wb / (2 * phi0));
            }

            bool bulge = Bulge && Data.HasBulgeData && Data.SubstrateExpansionPerK != 0;
            if (bulge)
            {
                bulgeRadiusM = CoatingThermal.BulgeRadiusM(wb, power, kappa, Data.SubstrateExpansionPerK, Data.SubstratePoisson);
                host.AddValue("thermalBulgeRadiusM", bulgeRadiusM);
                var warn = Data.HalfSpaceWarning(wb);
                if (warn != null) { string msg = host.Where("thermal") + ": " + warn; if (!host.Warnings.Contains(msg)) host.Warnings.Add(msg); }
            }

            var q2 = p.WithSpectrum(ax, ay);
            if (p.Profile != null && p.Profile.Exact && (anyDn || bulge))
            {
                var prof = p.Profile.Clone();
                var basisT = prof.Basis; int M = basisT.M, nf = prof.Omega.Length;
                if (anyDn && (pathSub != 0 || pathFilm != 0))
                    foreach (var data in new[] { prof.Data, prof.DataY })
                    {
                        if (data == null) continue;
                        for (int m = 0; m < M; m++)
                        {
                            double r = basisT.Radius[m];
                            double x = r * r / (wb * wb);
                            double screen = pathSub * (CoatingThermal.Shape(x) - 1) + pathFilm * (Math.Exp(-2 * x) - 1);
                            for (int f = 0; f < nf; f++) data[m * nf + f] *= Complex.FromPolarCoordinates(1, prof.Omega[f] / C * screen);
                        }
                    }
                if (bulge)
                {
                    // the outward bulge moves the edges away from the beam relative to the centre: a convex mirror (negative sag in the mirror sign)
                    var sag = new double[M];
                    for (int m = 0; m < M; m++) sag[m] = -CoatingThermal.BulgeHeightM(basisT.Radius[m], wb, power, kappa, Data.SubstrateExpansionPerK, Data.SubstratePoisson);
                    FaceScreen.Apply(prof, sag, Stack.Incident.IndexAt, Stack.Incident.IndexAt, true, Math.Cos(ThetaRad));
                }
                q2.Profile = prof;
            }
            return q2;
        }
    }
}
