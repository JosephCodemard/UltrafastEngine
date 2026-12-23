// The Bragg grating of the "bidirectional" element: n(z) = n + dn(z) cos theta(z), with a uniform, linearly chirped or tabulated
// period and an apodised index modulation. Used by Bidirectional.cs (characteristic solver) and BidirectionalSpectral.cs.
//
//   sealed class BraggGratingSpec          the parsed "grating" object of the element
//   sealed class BraggProfile
//       BraggProfile(BraggGratingSpec, Func<double,double> index, double omegaRef, double lengthM)   throws ArgumentException
//       double Kappa(double z)             kappa(z) = dn(z) omegaRef / (2 c)                (1/m)
//       double Theta(double z)             theta(z) = 2 pi integral_0^z dz' / period(z')     (rad)
//       double Detuning(double z, double k0)   delta(z) = k0 - pi / period(z)                (1/m)
//       double Phi(double z, double k0)    phi(z) = 2 k0 z - theta(z), so d phi / dz = 2 delta
//       double MaxKappa, MaxSlopeRatio; double MaxAbsDetuning(k0); double MaxDetuningRate
//
// A positive chirp (chirpMPerM = d lambda_B / dz) puts longer Bragg wavelengths deeper in the grating. The mean index is constant.
// A linear chirp has a linear period with d(2 n_c period)/dz = chirpMPerM, n_c the index at the centre's Bragg wavelength; a tabulated
// profile sets the period at each node from the index at that node's Bragg wavelength, so every node resonates at its own wavelength.

using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Engine
{
    /// <summary>The "grating" object of the bidirectional element as read from the system file.</summary>
    public sealed class BraggGratingSpec
    {
        public double PeriodM = double.NaN, BraggWavelengthM = double.NaN, IndexModulation = double.NaN;
        /// <summary>d(lambda_B)/dz of the nominal Bragg wavelength (dimensionless); 0: no chirp.</summary>
        public double ChirpMPerM;
        /// <summary>Tabulated nominal Bragg wavelength (both null: not tabulated).</summary>
        public double[] ProfileZM, ProfileWavelengthM;
        /// <summary>"uniform", "gaussian", "raisedCosine" or "table".</summary>
        public string Apodisation = "uniform";
        public double FwhmM = double.NaN, FlatFraction;
        public double[] TableZM, TableValues;

        public bool IsUniform => ChirpMPerM == 0 && ProfileZM == null && Apodisation == "uniform";
    }

    /// <summary>Period and coupling of a Bragg grating along the medium.</summary>
    public sealed class BraggProfile
    {
        private readonly BraggGratingSpec _g;
        private readonly double _l, _kappa0, _period0;
        // piecewise-linear period: nodes, period at the nodes, theta at the nodes
        private readonly double[] _z, _p, _theta;

        public BraggProfile(BraggGratingSpec g, Func<double, double> index, double omegaRef, double lengthM)
        {
            _g = g; _l = lengthM;
            double c0 = PhysicalConstants.SpeedOfLightMPerS;
            _kappa0 = g.IndexModulation * omegaRef / (2 * c0);
            CheckApodisation();
            double IndexAtWavelength(double lambda) => index(2 * Math.PI * c0 / lambda);
            if (g.ProfileZM != null)
            {
                CheckTable(g.ProfileZM, g.ProfileWavelengthM, "braggWavelengthProfile", "braggWavelengthM");
                if (g.ProfileWavelengthM.Any(x => !(x > 0))) throw new ArgumentException("braggWavelengthProfile.braggWavelengthM must be positive everywhere");
                // each node resonates at its own Bragg wavelength: period = lambda_B(z) / (2 n(lambda_B(z)))
                var z = new List<double> { 0 };
                z.AddRange(g.ProfileZM.Where(x => x > 0 && x < lengthM));
                z.Add(lengthM);
                _z = z.ToArray();
                _p = _z.Select(x => { double lb = Interpolate(g.ProfileZM, g.ProfileWavelengthM, x); return lb / (2 * IndexAtWavelength(lb)); }).ToArray();
            }
            else
            {
                double nc, centre = g.PeriodM;
                if (double.IsNaN(centre))
                {
                    nc = IndexAtWavelength(g.BraggWavelengthM);
                    centre = g.BraggWavelengthM / (2 * nc);
                }
                else nc = index(omegaRef);
                double slope = g.ChirpMPerM / (2 * nc);
                _z = new[] { 0, lengthM };
                _p = new[] { centre - 0.5 * slope * lengthM, centre + 0.5 * slope * lengthM };
                _period0 = centre;
            }
            if (_p.Any(x => !(x > 0))) throw new ArgumentException("the grating period is zero or negative somewhere along the medium; reduce chirpMPerM");
            _theta = new double[_z.Length];
            for (int i = 1; i < _z.Length; i++) _theta[i] = _theta[i - 1] + Turn(i - 1, _z[i]);
        }

        public double LengthM => _l;
        /// <summary>The period at the centre (uniform gratings: everywhere).</summary>
        public double CentrePeriodM => _g.ProfileZM != null ? Period(0.5 * _l) : _period0;

        private static void CheckTable(double[] z, double[] v, string name, string values)
        {
            if (z == null || v == null || z.Length != v.Length || z.Length < 2) throw new ArgumentException(name + " needs zM and " + values + " of equal length (two points or more)");
            for (int i = 1; i < z.Length; i++) if (!(z[i] > z[i - 1])) throw new ArgumentException(name + ".zM must increase strictly");
        }

        private void CheckCovers(double[] z, string name)
        {
            if (z[0] > 1e-9 * _l || z[z.Length - 1] < _l * (1 - 1e-9)) throw new ArgumentException(name + ".zM must cover the medium from 0 to lengthM");
        }

        private void CheckApodisation()
        {
            if (_g.ProfileZM != null) { CheckTable(_g.ProfileZM, _g.ProfileWavelengthM, "braggWavelengthProfile", "braggWavelengthM"); CheckCovers(_g.ProfileZM, "braggWavelengthProfile"); }
            switch (_g.Apodisation)
            {
                case "uniform": return;
                case "gaussian":
                    if (!(_g.FwhmM > 0)) throw new ArgumentException("apodization \"gaussian\" needs a positive fwhmM");
                    return;
                case "raisedCosine":
                    if (!(_g.FlatFraction >= 0 && _g.FlatFraction < 1)) throw new ArgumentException("apodization \"raisedCosine\" needs flatFraction from 0 to below 1");
                    return;
                case "table":
                    CheckTable(_g.TableZM, _g.TableValues, "apodization", "values");
                    CheckCovers(_g.TableZM, "apodization");
                    return;
                default:
                    throw new ArgumentException("unknown apodization kind \"" + _g.Apodisation + "\" (uniform, gaussian, raisedCosine, table)");
            }
        }

        private static double Interpolate(double[] x, double[] y, double at)
        {
            int i = 0;
            while (i < x.Length - 2 && at > x[i + 1]) i++;
            double t = (at - x[i]) / (x[i + 1] - x[i]);
            return y[i] + t * (y[i + 1] - y[i]);
        }

        private int Piece(double z)
        {
            int i = 0;
            while (i < _z.Length - 2 && z > _z[i + 1]) i++;
            return i;
        }

        private double Slope(int i) => (_p[i + 1] - _p[i]) / (_z[i + 1] - _z[i]);

        /// <summary>theta gained from the start of piece i to z: (2 pi / s) log(1 + s dz / period) for a linear period.</summary>
        private double Turn(int i, double z)
        {
            double s = Slope(i), dz = z - _z[i];
            return s == 0 ? 2 * Math.PI * dz / _p[i] : 2 * Math.PI / s * Log1P(s * dz / _p[i]);
        }

        private static double Log1P(double x)
        {
            double u = 1 + x;
            return u == 1 ? x : Math.Log(u) * x / (u - 1);
        }

        public double Period(double z) { int i = Piece(z); return _p[i] + Slope(i) * (z - _z[i]); }
        public double Theta(double z) { int i = Piece(z); return _theta[i] + Turn(i, z); }
        public double Detuning(double z, double k0) => k0 - Math.PI / Period(z);
        public double Phi(double z, double k0) => 2 * k0 * z - Theta(z);

        /// <summary>The apodisation a(z).</summary>
        public double Shape(double z)
        {
            switch (_g.Apodisation)
            {
                case "gaussian":
                    double u = (z - 0.5 * _l) / _g.FwhmM;
                    return Math.Exp(-4 * Math.Log(2) * u * u);
                case "raisedCosine":
                    double x = Math.Abs(z - 0.5 * _l) / (0.5 * _l), f = _g.FlatFraction;
                    if (x <= f) return 1;
                    double c = Math.Cos(0.5 * Math.PI * Math.Min(1, (x - f) / (1 - f)));
                    return c * c;
                case "table": return Interpolate(_g.TableZM, _g.TableValues, z);
                default: return 1;
            }
        }

        public double Kappa(double z) => _kappa0 * Shape(z);

        /// <summary>The largest |a(z)| on the medium.</summary>
        private double MaxShape
        {
            get
            {
                if (_g.Apodisation != "table") return 1;
                double m = Math.Max(Math.Abs(Shape(0)), Math.Abs(Shape(_l)));
                for (int i = 0; i < _g.TableZM.Length; i++)
                    if (_g.TableZM[i] > 0 && _g.TableZM[i] < _l) m = Math.Max(m, Math.Abs(_g.TableValues[i]));
                return m;
            }
        }

        /// <summary>The largest |kappa(z)| (1/m).</summary>
        public double MaxKappa => Math.Abs(_kappa0) * MaxShape;

        /// <summary>The largest |d kappa / dz| over the largest |kappa| (1/m).</summary>
        public double MaxSlopeRatio
        {
            get
            {
                switch (_g.Apodisation)
                {
                    case "gaussian": return Math.Sqrt(8 * Math.Log(2) / Math.E) / _g.FwhmM;
                    case "raisedCosine": return Math.PI / ((1 - _g.FlatFraction) * _l);
                    case "table":
                        double m = 0, top = MaxShape;
                        for (int i = 1; i < _g.TableZM.Length; i++)
                            m = Math.Max(m, Math.Abs(_g.TableValues[i] - _g.TableValues[i - 1]) / (_g.TableZM[i] - _g.TableZM[i - 1]));
                        return top > 0 ? m / top : 0;
                    default: return 0;
                }
            }
        }

        /// <summary>The largest |delta(z)| (1/m); the period is monotonic on each piece, so it is at a node.</summary>
        public double MaxAbsDetuning(double k0) => _p.Max(x => Math.Abs(k0 - Math.PI / x));

        /// <summary>The largest |d delta / dz| = pi |d period / dz| / period^2 (1/m^2).</summary>
        public double MaxDetuningRate
        {
            get
            {
                double m = 0;
                for (int i = 0; i < _z.Length - 1; i++)
                {
                    double p = Math.Min(_p[i], _p[i + 1]);
                    m = Math.Max(m, Math.PI * Math.Abs(Slope(i)) / (p * p));
                }
                return m;
            }
        }
    }
}
