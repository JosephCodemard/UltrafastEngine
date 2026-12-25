// Rate equations on a state vector along a sampled time axis: the integrator behind the plasma density history
// (PlasmaResponse.History) and, later, the user rate hooks and population states.
//
// Main types:
//   enum RateIntegrator { Euler, Rk4, Exponential }            key ionization.integrator ("euler" default, "rk4", "exponential")
//   interface IRateModel                                       dy/dt = f(t, y; drive at sample i + s), clamp, stiffness bound
//     int StateCount; void Derivative(int i, double s, double[] y, double[] dy); double MaxRate(int i, double[] y); void Clamp(double[] y)
//   static class RateSystem
//     RateIntegrator Parse(string)                              "euler" | "rk4" | "exponential" (case-insensitive), else a JsonException
//     int SubSteps(double maxRate, double dt)                   n with maxRate * dt / n <= MaxRateStep (0.05)
//     void Rk4Interval(IRateModel m, int i, double dt, double[] y, RateScratch s)   classical RK4 from t_i to t_i + dt, drive interpolated linearly
//   sealed class RateScratch                                  per-worker work arrays (no allocation in the time loop)
//   sealed class PlasmaRates : IRateModel (internal)           state (rho, ionised_k[, population states]): generation, avalanche, recombination of PlasmaResponse
//     double Euler(...), Rk4(...), Exponential(...)             the three paths of PlasmaResponse.History; return the peak density
//     PopulationHistory[] Populations                           after Rk4: the histories of the coupled populations (Physics/UserPopulation.cs)
//
// With electron attachment or ion-ion recombination (ionization.attachmentRatePerS, ionIonRecombinationM3PerS, negativeIonDensityM3) the
// state holds the negative ions rho_neg after the depletion states: d rho / dt loses eta rho and beta rho (rho + rho_neg) (the positive
// ions, by charge neutrality), d rho_neg / dt = eta rho - beta_np rho_neg (rho + rho_neg).
//
// With ionization.holes the state holds the hole density rho_h after the depletion states: d rho_h / dt = G + A - rho / tau_pair
// - beta rho rho_h - rho_h / tau_h,trap, and the electrons lose rho / tau_e,trap as well. With ionization.electronTemperature (rk4) the state
// holds the electron energy density u = 3/2 rho kB Te and the energy given to the lattice h:
//   du/dt = P_IB - dh/dt - U A_drude - 3/2 kB Te L_e + 3/2 kB T_birth G,   dh/dt = 3/2 kB rho (Te - T_L) / tau_eph,   Te = max(T_L, 2u / (3 kB rho))
// with P_IB = 2 k0 Im(dn_e(omega0)) I the inverse-bremsstrahlung power density and L_e the rate at which electrons are lost.
//
// The Euler path is today's forward-Euler loop, unchanged term by term (bit-identical results). A channel with a user ionisation rate
// (Physics/UserIonizationRate.cs) takes W from an array evaluated once over the samples; the RK4 path interpolates that array linearly. The RK4 path samples the outputs
// (density before sample i, ionisation power at sample i) at the grid times and integrates between them with sub-steps. User recombination
// and avalanche rates (Physics/UserPlasmaRates.cs) depend on the density: a StateRateEvaluator evaluates them at every sample (Euler) or
// stage (RK4); without them both paths are unchanged. Populations coupled to the plasma (Physics/UserPopulation.cs) extend the RK4 state vector:
// their rates read rho, G_ion (the generation sum) and G_aval (the avalanche rate) at each stage and may add to d rho / dt.
using System;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>Time integrator of a rate system: forward Euler on the sample grid (default), classical RK4 with sub-steps, or the exponential integrator (exact avalanche / linear loss per step).</summary>
    public enum RateIntegrator { Euler, Rk4, Exponential }

    /// <summary>A rate system dy/dt = f(t, y) whose drive (intensity, field) is sampled on a time grid. <c>Derivative(i, s, y, dy)</c> evaluates
    /// f at t_i + s (t_{i+1} - t_i), 0 &lt;= s &lt;= 1, with the drive interpolated linearly between samples i and i + 1.</summary>
    public interface IRateModel
    {
        int StateCount { get; }
        void Derivative(int i, double s, double[] y, double[] dy);
        /// <summary>An upper bound (1/s) of the fastest rate of the system over [t_i, t_{i+1}] starting from state y: sets the sub-step count.</summary>
        double MaxRate(int i, double[] y);
        /// <summary>Brings a state back into its physical range (densities not negative, depletion not beyond the neutral density).</summary>
        void Clamp(double[] y);
    }

    /// <summary>Work arrays of <see cref="RateSystem.Rk4Interval"/> for one worker (one per thread; not shared).</summary>
    public sealed class RateScratch
    {
        internal readonly double[] K1, K2, K3, K4, Tmp;
        public RateScratch(int n) { K1 = new double[n]; K2 = new double[n]; K3 = new double[n]; K4 = new double[n]; Tmp = new double[n]; }
    }

    /// <summary>The integrators of a rate system (<see cref="IRateModel"/>).</summary>
    public static class RateSystem
    {
        /// <summary>Largest rate x sub-step of the RK4 path (its local error per sub-step is then below about 0.05^5 / 120 = 3e-9 of the state).</summary>
        public const double MaxRateStep = 0.05;
        /// <summary>Upper limit of the sub-steps per sample interval (a guard against a non-finite rate bound).</summary>
        public const int MaxSubSteps = 1 << 20;
        /// <summary>Why an element with an RK4 rate system stays on the CPU.</summary>
        public const string Rk4DeviceReason = "ionization.integrator \"rk4\", which the device plasma kernel does not have (it integrates with forward Euler); the CPU runs the element";

        /// <summary>The integrator named by the key <c>ionization.integrator</c>: "euler" (null too), "rk4" or "exponential".</summary>
        public static RateIntegrator Parse(string name)
        {
            if (name == null || string.Equals(name, "euler", StringComparison.OrdinalIgnoreCase)) return RateIntegrator.Euler;
            if (string.Equals(name, "rk4", StringComparison.OrdinalIgnoreCase)) return RateIntegrator.Rk4;
            if (string.Equals(name, "exponential", StringComparison.OrdinalIgnoreCase)) return RateIntegrator.Exponential;
            throw new Serialization.JsonException("ionization.integrator: \"" + name + "\" is not an integrator; use \"euler\" (forward Euler on the time grid, the default), \"rk4\" (classical Runge-Kutta with sub-steps) or \"exponential\" (exact avalanche and recombination per step)");
        }

        /// <summary>The number of sub-steps n (at least 1) for which maxRate dt / n &lt;= <see cref="MaxRateStep"/>.</summary>
        public static int SubSteps(double maxRate, double dt)
        {
            double x = Math.Abs(maxRate * dt) / MaxRateStep;
            if (!(x > 1)) return 1;
            if (!(x < MaxSubSteps)) return MaxSubSteps;
            return (int)Math.Ceiling(x * (1 - 1e-12));   // a rate x dt of exactly k x 0.05 up to rounding gives k sub-steps
        }

        /// <summary>Advances y from t_i to t_i + dt (the next sample) with classical RK4 in <see cref="SubSteps"/> equal sub-steps, the drive linearly
        /// interpolated between samples i and i + 1; the state is clamped after each sub-step.</summary>
        public static void Rk4Interval(IRateModel m, int i, double dt, double[] y, RateScratch w)
        {
            int ns = SubSteps(m.MaxRate(i, y), dt), n = m.StateCount;
            double h = dt / ns, ds = 1.0 / ns;
            double[] k1 = w.K1, k2 = w.K2, k3 = w.K3, k4 = w.K4, tmp = w.Tmp;
            for (int j = 0; j < ns; j++)
            {
                double s0 = j * ds, sm = (j + 0.5) * ds, s1 = j + 1 == ns ? 1.0 : (j + 1) * ds;
                m.Derivative(i, s0, y, k1);
                for (int q = 0; q < n; q++) tmp[q] = y[q] + 0.5 * h * k1[q];
                m.Derivative(i, sm, tmp, k2);
                for (int q = 0; q < n; q++) tmp[q] = y[q] + 0.5 * h * k2[q];
                m.Derivative(i, sm, tmp, k3);
                for (int q = 0; q < n; q++) tmp[q] = y[q] + h * k3[q];
                m.Derivative(i, s1, tmp, k4);
                for (int q = 0; q < n; q++) y[q] += h / 6 * (k1[q] + 2 * k2[q] + 2 * k3[q] + k4[q]);
                m.Clamp(y);
            }
        }
    }

    /// <summary>The plasma rate system of <see cref="PlasmaResponse"/>: state y = (rho, ionised_0, ..., ionised_{K-1}) (1/m^3),
    /// d ionised_k / dt = W_k (rho_n,k - ionised_k), d rho / dt = sum_k W_k (rho_n,k - ionised_k) + sigma I / U rho - rho / tau_rec - beta rho^2.</summary>
    internal sealed class PlasmaRates : IRateModel
    {
        private readonly PlasmaResponse _p;
        private readonly ResponseContext _ctx;
        private readonly double _sigma, _uMean, _n0, _c;
        private readonly int _k;
        private readonly bool[] _quasiStatic;
        private readonly YudinIvanovRate[] _yi;     // channel k in carrier-resolved mode with the Yudin-Ivanov sub-cycle shape, else null
        private readonly bool[] _oriented;          // channel k is a molecular rate that depends on the sign of the field
        // user ionisation rates (ExpressionIonizationRate): W of channel k at every sample, evaluated once (drive-only); null for a built-in channel
        private readonly double[][] _user;
        // of a user rate: the part made at the field crests (carrier-resolved: booked per instantaneous intensity) and the part that keeps the
        // built-in model's birth phase (envelope: the drift-deficit refund); the rest is a cycle-averaged rate with a uniform birth phase
        private readonly double[][] _userCrest, _userBirth;
        // false when a user plasma index decides what the Drude heating is: the avalanche energy is then checked after the index (PlasmaResponse.Run)
        private readonly bool _checkAvalanche;
        /// <summary>Optional output: the avalanche power density whose energy comes from the Drude heating, (A - field part) U (W/m^3), at every sample.</summary>
        public double[] AvalancheDrudeWPerM3 { get; set; }
        // user recombination / avalanche rates (state-dependent; null when the plasma has none)
        private readonly StateRateEvaluator _hooks;
        // populations coupled to this plasma (null when there are none): states after rho and the depletion states
        private readonly PopulationRun[] _pops;
        private readonly int _popStates;
        // persisting coupled populations: the index in y of the electrons they hold (-1: none)
        private readonly int _held = -1;
        /// <summary>The histories of the coupled populations after <see cref="Rk4"/> (null without populations).</summary>
        public PopulationHistory[] Populations { get; private set; }
        // index of the negative-ion state in y (-1: none), and its peak
        private readonly int _neg;
        public double PeakNegativeIonM3 { get; private set; }
        public double PeakHoleM3 { get; private set; }
        // indices of the hole, electron-energy and lattice-heat states in y (-1: none)
        private readonly int _hole, _u;
        // the share of the built-in avalanche's inverse-bremsstrahlung power that ionises (1 unless avalancheHeatFraction > 0)
        private readonly double _avalancheShare = 1;
        private const double KB = 1.380649e-23;
        /// <summary>Optional outputs, one value per sample (hole density, electron temperature, collision rate), and the end values of u and h.</summary>
        public PlasmaExtras Extras { get; set; }
        /// <summary>The depletion states at the end of the window (they only grow: their peaks).</summary>
        public double[] FinalIonised { get; private set; }
        /// <summary>The state the previous pass left after the dark gap (ionization.persist; the layout of <see cref="PlasmaPersistence"/>), or null:
        /// the window then starts from the prepared densities.</summary>
        public double[] Carried { get; set; }
        /// <summary>The state at the end of the window, in the layout of <see cref="Carried"/> (null unless the plasma persists).</summary>
        public double[] EndState { get; private set; }

        private double InitialElectrons => Carried != null ? Carried[PlasmaPersistence.Electrons] : _p.InitialDensityM3;
        private double InitialNegative => _neg < 0 ? 0 : Carried != null ? Carried[PlasmaPersistence.Negative] : _p.InitialNegativeIonDensityM3;

        private void Depleted(double[] ionised, int off)
        {
            if (Carried != null) for (int k = 0; k < _k; k++) ionised[off + k] = Carried[PlasmaPersistence.Depletion + k];
        }

        private void Keep(double rho, double negative, double hole, double energy, double[] ionised, int off)
        {
            if (_p.Persistence == null) return;
            EndState = new double[PlasmaPersistence.Depletion + _k + (_held >= 0 ? 1 + _popStates : 0)];
            EndState[PlasmaPersistence.Electrons] = rho; EndState[PlasmaPersistence.Negative] = negative;
            EndState[PlasmaPersistence.Holes] = hole; EndState[PlasmaPersistence.Energy] = energy;
            Array.Copy(ionised, off, EndState, PlasmaPersistence.Depletion, _k);
            if (_held < 0) return;
            EndState[PlasmaPersistence.Depletion + _k] = ionised[_held];
            Array.Copy(ionised, 1 + _k + ExtraStates, EndState, PlasmaPersistence.Depletion + _k + 1, _popStates);
        }

        public PlasmaRates(PlasmaResponse p, ResponseContext ctx)
        {
            _p = p; _ctx = ctx; _c = PhysicalConstants.SpeedOfLightMPerS;
            _n0 = double.IsNaN(ctx.N0) ? p.N0 : ctx.N0;
            _sigma = p.AvalancheCrossSection(ctx.Omega0, _n0);
            _uMean = p.MeanEnergyJ;
            _k = p.Channels.Count;
            _neg = p.HasIons ? 1 + _k : -1;
            _hole = p.Holes ? 1 + _k : -1;   // never with ions (refused)
            _u = p.ElectronTemperature != null ? 1 + _k + (_neg >= 0 || _hole >= 0 ? 1 : 0) : -1;
            _avalancheShare = p.ElectronTemperature != null ? 1 - p.ElectronTemperature.AvalancheHeatFraction : 1;
            _quasiStatic = new bool[_k]; _yi = new YudinIvanovRate[_k]; _oriented = new bool[_k];
            // carrier-resolved: quasi-static rate at the instantaneous field |E| = sqrt(I_inst / (n0 c eps0))
            for (int k = 0; k < _k; k++)
            {
                _quasiStatic[k] = ctx.CarrierResolved && ctx.InstantIntensity != null && !double.IsNaN(p.Channels[k].Rate.StaticRate(1));
                if (_quasiStatic[k]) { _yi[k] = p.Channels[k].Rate as YudinIvanovRate; _oriented[k] = ctx.Field != null && p.Channels[k].Rate is MoAdkRate m && m.Oriented; }
            }
            for (int k = 0; k < _k; k++)
            {
                if (!(p.Channels[k].Rate is ExpressionIonizationRate u)) continue;
                if (_user == null) { _user = new double[_k][]; _userCrest = new double[_k][]; _userBirth = new double[_k][]; }
                _quasiStatic[k] = ctx.CarrierResolved && ctx.InstantIntensity != null && u.IsQuasiStatic;
                _user[k] = new double[ctx.N]; _userCrest[k] = new double[ctx.N]; _userBirth[k] = new double[ctx.N];
                u.RateArray(ctx, _n0, _user[k], _userCrest[k], _userBirth[k]);
            }
            _checkAvalanche = !p.HasIndexHooks;
            if (p.Hooks != null && !p.Hooks.IsEmpty) _hooks = p.Hooks.NewEvaluator(p, ctx, _n0, _sigma, _uMean);
            if (p.Populations.Count > 0)
            {
                _pops = new PopulationRun[p.Populations.Count];
                int first = 1 + _k + ExtraStates, off = first;
                for (int q = 0; q < _pops.Length; q++) { _pops[q] = p.Populations[q].NewRun(ctx, off); off += _pops[q].StateCount; }
                _popStates = off - first;
                if (p.Persistence != null) _held = off;
            }
        }

        /// <summary>The neutrals left over all first-stage channels (1/m^3), from the depletion states ionised[off + k].</summary>
        private double NeutralsLeft(double[] ionised, int off)
        {
            double s = 0;
            for (int k = 0; k < _k; k++) if (_p.Channels[k].Parent < 0) s += Math.Max(0, _p.Channels[k].DensityM3 - ionised[off + k]);
            return s;
        }

        /// <summary>What channel k can still ionise: the neutrals, or the ions of the stage below it that it has not ionised yet.</summary>
        private double Available(int k, double[] ionised, int off)
        {
            var ch = _p.Channels[k];
            return Math.Max(0, (ch.Parent < 0 ? ch.DensityM3 : ionised[off + ch.Parent]) - ionised[off + k]);
        }

        private double Ceiling(int k, double[] ionised, int off) => _p.Channels[k].Parent < 0 ? _p.Channels[k].DensityM3 : ionised[off + _p.Channels[k].Parent];

        /// <summary>Reports the largest avalanche excess of this call to the response (the warning).</summary>
        private void Finish()
        {
            if (_hooks != null && _hooks.ExcessRatio > 0) _p.NoteAvalancheExcess(_hooks.ExcessRatio, _hooks.ExcessT, _hooks.ExcessRho, _hooks.ExcessI);
        }

        /// <summary>The rate of channel k at sample i + s (s in [0, 1]): a user rate interpolated linearly between its samples, a built-in model at
        /// the interpolated drive.</summary>
        private double RateAt(int k, int i, double s, double I, double iInst) => _user != null && _user[k] != null ? Drive(_user[k], i, s)
            : _oriented[k] && Drive(_ctx.Field, i, s) < 0 ? _p.Channels[k].Rate.StaticRate(-Field(iInst)) : Rate(k, I, iInst);

        public int StateCount => 1 + _k + ExtraStates + _popStates + (_held >= 0 ? 1 : 0);
        private int ExtraStates => (_neg >= 0 || _hole >= 0 ? 1 : 0) + (_u >= 0 ? 2 : 0);

        private double Field(double iInst) => Math.Sqrt(Math.Max(0, iInst) / (_n0 * _c * PlasmaResponse.RateConstants.Eps0FPerM));
        private double Rate(int k, double I, double iInst)
        {
            if (_yi[k] != null)
            {
                // the PPT rate of the envelope times the sub-cycle shape at the phase of this sample: E^2 = 2 <E^2> cos^2 phi
                if (!(I > 0)) return 0;
                double sin2 = Math.Min(1, Math.Max(0, 1 - iInst / (2 * I)));
                return _yi[k].Rate(I) * YudinIvanovRate.Shape(_yi[k].B(I), sin2);
            }
            return _quasiStatic[k] ? _p.Channels[k].Rate.StaticRate(Field(iInst)) : _p.Channels[k].Rate.Rate(I);
        }
        private double Recombination(double r, double pos) => (double.IsInfinity(_p.RecombinationTimeS) ? 0 : r / _p.RecombinationTimeS) + _p.RecombinationBetaM3PerS * r * pos;
        private double InitialHoles => Carried != null ? Carried[PlasmaPersistence.Holes] : double.IsNaN(_p.InitialHoleDensityM3) ? _p.InitialDensityM3 : _p.InitialHoleDensityM3;
        private double Loss(double r, double tau) => double.IsInfinity(tau) ? 0 : r / tau;

        private double Temperature(double r, double u)
        {
            double tl = _p.ElectronTemperature.LatticeTemperatureK;
            return r > 0 ? Math.Max(tl, u / (1.5 * KB * r)) : tl;
        }

        /// <summary>Sets the electrons' temperature and collision time for the rates that follow; returns the collision rate (1/s).</summary>
        private double Electrons(int i, double s, double r, double I, double u, out double te)
        {
            te = Temperature(r, u);
            double tau = _p.CollisionTimeS;
            if (_hooks == null) return 1 / tau;
            _hooks.Electrons(te, tau);
            if (!_hooks.HasCollisionRate) return 1 / tau;
            double nu = _hooks.CollisionRate(i, s, r, I, 1 / tau);
            _hooks.Electrons(te, 1 / nu);
            return nu;
        }

        /// <summary>P_IB / (rho I) = 2 k0 Im(dn_e(omega0)) / rho at collision rate nu.</summary>
        private double HeatingPerElectron(double nu)
        {
            if (!_p.Absorption) return 0;
            double w0 = _ctx.Omega0, x = nu / w0;
            return 2 * (w0 / _c) * x / (2 * _n0 * _p.CriticalDensityM3(w0) * (1 + x * x));
        }
        /// <summary>d rho_neg / dt: attachment less the ion-ion recombination with the positive ions (rho + rho_neg).</summary>
        private double NegativeIonRate(double r, double rn) => _p.AttachmentRatePerS * r - _p.IonIonRecombinationM3PerS * rn * (r + rn);

        /// <summary>Books the ionisation power of channel k at sample i (generation g = W avail): a built-in channel as a whole (at the crests when
        /// quasi-static, else cycle-averaged; the birth-phase deficit when it has a static limit); a user rate by parts (<see cref="ExpressionIonizationRate.RateArray"/>):
        /// its crest part at the crests, the rest cycle-averaged, and only its birth part gets the deficit.</summary>
        private void Book(int k, int i, double g, double avail, bool quasiStatic, double I, ref double loss, double[] driftDeficit, double[] lossQuasiStaticWPerM3)
        {
            var ch = _p.Channels[k];
            if (_user != null && _user[k] != null)
            {
                double gc = quasiStatic && lossQuasiStaticWPerM3 != null ? Math.Min(g, _userCrest[k][i] * avail) : 0;
                if (gc > 0) lossQuasiStaticWPerM3[i] += gc * ch.Rate.EnergyJ;
                loss += (g - gc) * ch.Rate.EnergyJ;
                if (driftDeficit != null && !quasiStatic && g > 0 && _p.DriftTable(k) is double[] ut)
                {
                    double gb = Math.Min(g, _userBirth[k][i] * avail);
                    if (gb > 0) driftDeficit[i] += gb * (1 - BirthPhase.FromTable(ut, I));
                }
                return;
            }
            if (quasiStatic && lossQuasiStaticWPerM3 != null && _yi[k] != null)
            {
                // Yudin-Ivanov births do not vanish where the field does (exp(-b) of the crest rate at a zero crossing), so the power g Ip cannot
                // be paid there by the instantaneous field: g Ip / I_inst is singular at every zero crossing, and the floor that cut it switched
                // single samples on and off under a 1e-13 change of the input. The field pays the births of each cycle in proportion to E^2
                // instead: P = g Ip (I_inst / I) / <S 2 cos^2 phi>, with <S 2 cos^2 phi> = 2 - f(b) (f = DriftFraction = <S 2 sin^2 phi>), so
                // P / I_inst is smooth and bounded. The cycle mean of P is W_PPT Ip at a fixed envelope; over a 30 fs pulse the sum differs from
                // sum g Ip by about 1e-3 at any sampling (measured; the envelope rate changes several times within a cycle on the wings, and the PPT
                // sum has square-root kinks at its channel closings), so AddShapedPower scales it, one optical period at a time, so that each electron costs Ip exactly.
                double iInst = _ctx.InstantIntensity[i], p = g * ch.Rate.EnergyJ;
                if (!(p > 0)) return;
                _shaped = _shaped ?? new double[_ctx.N]; _shapedTargets = _shapedTargets ?? new double[_ctx.N];
                double booked = I > 0 && iInst > 0 ? p * (iInst / I) / (2 - YudinIvanovRate.DriftFraction(_yi[k].B(I))) : 0;
                _shaped[i] += booked; _shapedTargets[i] += p; _shapedTarget += p;
            }
            else if (quasiStatic && lossQuasiStaticWPerM3 != null) lossQuasiStaticWPerM3[i] += g * ch.Rate.EnergyJ; else loss += g * ch.Rate.EnergyJ;
            if (driftDeficit != null && !quasiStatic && g > 0 && _p.DriftTable(k) is double[] tab) driftDeficit[i] += g * (1 - BirthPhase.FromTable(tab, I));
        }

        private double[] _shaped, _shapedTargets;
        private double _shapedTarget;

        /// <summary>Adds the ionisation power of the Yudin-Ivanov channels (<see cref="Book"/>) to <paramref name="lossQuasiStaticWPerM3"/>, scaled
        /// one optical period at a time so that its sum over each period is the sum of g Ip there (the field pays Ip for every electron, where
        /// the electron is born). A period whose shape books nothing (the instantaneous intensity is zero at all its samples) puts its power into
        /// the cycle-averaged <paramref name="lossWPerM3"/> at its own samples, so no energy is dropped. Called once after the integration.</summary>
        public void AddShapedPower(double[] lossQuasiStaticWPerM3, double[] lossWPerM3)
        {
            if (_shaped == null || lossQuasiStaticWPerM3 == null || !(_shapedTarget > 0)) return;
            int n = _shaped.Length;
            double dt = n > 1 ? _ctx.T[1] - _ctx.T[0] : 0;
            // a whole period (any phase): the sum of cos^2 over it is the cycle mean, so the scale corrects only the sampling (about 1e-3)
            int w = dt > 0 && _ctx.Omega0 > 0 ? Math.Max(1, (int)Math.Round(2 * Math.PI / _ctx.Omega0 / dt)) : n;
            DistributeShaped(_shaped, _shapedTargets, w, lossQuasiStaticWPerM3, lossWPerM3);
        }

        /// <summary>The booking of <see cref="AddShapedPower"/>: per window of <paramref name="window"/> samples, <paramref name="shaped"/> scaled to the
        /// sum of <paramref name="targets"/> there goes into <paramref name="quasiStatic"/>; a window whose shape sums to zero puts its targets into
        /// <paramref name="cycleAveraged"/> (or, without one, into <paramref name="quasiStatic"/>). The sum added always equals the sum of the targets.</summary>
        internal static void DistributeShaped(double[] shaped, double[] targets, int window, double[] quasiStatic, double[] cycleAveraged)
        {
            int n = shaped.Length; window = Math.Max(1, window);
            for (int s0 = 0; s0 < n; s0 += window)
            {
                int s1 = Math.Min(n, s0 + window);
                double booked = 0, target = 0;
                for (int i = s0; i < s1; i++) { booked += shaped[i]; target += targets[i]; }
                if (!(target > 0)) continue;
                if (booked > 0) { double scale = target / booked; for (int i = s0; i < s1; i++) quasiStatic[i] += shaped[i] * scale; }
                else { var dst = cycleAveraged ?? quasiStatic; for (int i = s0; i < s1; i++) dst[i] += targets[i]; }
            }
        }

        /// <summary>Forward Euler on the sample grid: today's loop of <see cref="PlasmaResponse.History"/>, term by term. Returns the peak density.</summary>
        public double Euler(double[] rho, double[] lossWPerM3, double[] driftDeficit, double[] lossQuasiStaticWPerM3)
        {
            if (_pops != null) throw new InvalidOperationException("a plasma with coupled populations integrates with rk4 (the compiler sets it)");
            var ctx = _ctx; int n = ctx.N, K = _k;
            var ionised = new double[K]; var before = new double[K];
            Depleted(ionised, 0);
            double r = InitialElectrons, dt = n > 1 ? ctx.T[1] - ctx.T[0] : 0, peak = r;
            double rn = InitialNegative, peakNeg = rn;
            if (_u >= 0) throw new InvalidOperationException("ionization.electronTemperature integrates with \"rk4\"");
            double rh = _hole >= 0 ? InitialHoles : 0, peakHole = rh;
            for (int i = 0; i < n; i++)
            {
                double I = ctx.Intensity[i];
                double gen = 0, loss = 0;
                double nLeft = _hooks != null && _hooks.NeedsNeutralsLeft ? NeutralsLeft(ionised, 0) : 0;
                Array.Copy(ionised, before, K);
                for (int k = 0; k < K; k++)
                {
                    bool quasiStatic = _quasiStatic[k];
                    double W = RateAt(k, i, 0, I, quasiStatic ? ctx.InstantIntensity[i] : 0);
                    double avail = Available(k, before, 0);
                    double g = W * avail;
                    gen += g;
                    Book(k, i, g, avail, quasiStatic, I, ref loss, driftDeficit, lossQuasiStaticWPerM3);
                    ionised[k] = Math.Min(Ceiling(k, ionised, 0), before[k] + g * dt);
                }
                double drho;
                if (_hooks == null)
                {
                    double aval = _p.Avalanche ? _sigma * I / _uMean * r : 0;
                    if (AvalancheDrudeWPerM3 != null) AvalancheDrudeWPerM3[i] = aval * _uMean;
                    rho[i] = r; lossWPerM3[i] = loss;
                    // term by term, so the density stays bit-identical to the loop this path replaced (RateSystemTests)
                    double pos = _hole >= 0 ? rh : r + rn;
                    double linear = double.IsInfinity(_p.RecombinationTimeS) ? 0 : r / _p.RecombinationTimeS, pairwise = _p.RecombinationBetaM3PerS * r * pos;
                    double pair = linear + pairwise;
                    drho = gen + aval - linear - pairwise;
                    if (_hole >= 0) { if (Extras?.RhoHole != null) Extras.RhoHole[i] = rh; rh = Math.Max(0, rh + (gen + aval - pair - Loss(rh, _p.HoleTrappingTimeS)) * dt); }
                }
                else
                {
                    double aval = _hooks.Avalanche(i, 0, r, I, _checkAvalanche, out double fieldPart);
                    // energyFrom "field": the field pays U per avalanche electron of those rules (booked with the ionisation power)
                    if (fieldPart > 0) loss += fieldPart * _uMean;
                    if (AvalancheDrudeWPerM3 != null) AvalancheDrudeWPerM3[i] = (aval - fieldPart) * _uMean;
                    rho[i] = r; lossWPerM3[i] = loss;
                    double pair = _hooks.Recombination(i, 0, r, I, nLeft, rn, _hole >= 0 ? rh : double.NaN);
                    drho = gen + aval - pair;
                    if (_hole >= 0) { if (Extras?.RhoHole != null) Extras.RhoHole[i] = rh; rh = Math.Max(0, rh + (gen + aval - pair - Loss(rh, _p.HoleTrappingTimeS)) * dt); }
                }
                if (_hole >= 0) { drho -= Loss(r, _p.ElectronTrappingTimeS); if (rh > peakHole) peakHole = rh; }
                if (_neg >= 0)
                {
                    drho -= _p.AttachmentRatePerS * r;
                    rn = Math.Max(0, rn + NegativeIonRate(r, rn) * dt);
                    if (rn > peakNeg) peakNeg = rn;
                }
                r = Math.Max(0, r + drho * dt);
                if (r > peak) peak = r;
            }
            Finish();
            Keep(r, rn, rh, 0, ionised, 0);
            FinalIonised = ionised; PeakNegativeIonM3 = peakNeg; PeakHoleM3 = peakHole;
            return peak;
        }

        /// <summary>Exponential integrator on the sample grid (built-in avalanche and recombination only). Per interval [t_i, t_i + dt]: the depletion
        /// ionised_k relaxes exactly at the mean rate of the two samples, the avalanche and first-order loss grow / decay as exp(a dt) with a the mean
        /// avalanche rate minus 1/tau_rec, two-body recombination is the exact Bernoulli solution of d rho / dt = a rho - beta rho^2, and the ionisation
        /// source (the change of the depletion states) is added half before and half after (Strang). rho[i] is the density at t_i (time-centred,
        /// so the half-step lag of forward Euler is gone); the ionisation power at sample i is booked as on the Euler path.</summary>
        public double Exponential(double[] rho, double[] lossWPerM3, double[] driftDeficit, double[] lossQuasiStaticWPerM3)
        {
            if (_neg >= 0) throw new InvalidOperationException("attachment and ion-ion recombination integrate with \"euler\" or \"rk4\"");
            if (_hole >= 0 || _u >= 0) throw new InvalidOperationException("ionization.holes and ionization.electronTemperature integrate with \"rk4\" (holes also \"euler\")");
            if (_pops != null || _hooks != null) throw new InvalidOperationException("the exponential integrator takes the built-in avalanche and recombination only; use ionization.integrator \"rk4\" with user rates or coupled populations");
            var ctx = _ctx; int n = ctx.N, K = _k;
            var ionised = new double[K];
            Depleted(ionised, 0);
            double r = InitialElectrons, peak = r, tauLoss = double.IsInfinity(_p.RecombinationTimeS) ? 0 : 1 / _p.RecombinationTimeS, beta = _p.RecombinationBetaM3PerS;
            for (int i = 0; i < n; i++)
            {
                double I = ctx.Intensity[i], loss = 0;
                for (int k = 0; k < K; k++)
                {
                    var ch = _p.Channels[k];
                    bool quasiStatic = _quasiStatic[k];
                    double avail = Math.Max(0, ch.DensityM3 - ionised[k]);
                    double g = RateAt(k, i, 0, I, quasiStatic ? ctx.InstantIntensity[i] : 0) * avail;
                    Book(k, i, g, avail, quasiStatic, I, ref loss, driftDeficit, lossQuasiStaticWPerM3);
                }
                double a0 = _p.Avalanche ? _sigma * I / _uMean : 0;
                if (AvalancheDrudeWPerM3 != null) AvalancheDrudeWPerM3[i] = a0 * r * _uMean;
                rho[i] = r; lossWPerM3[i] = loss;
                if (i + 1 < n)
                {
                    double dt = ctx.T[i + 1] - ctx.T[i], I1 = ctx.Intensity[i + 1];
                    double dIon = 0;
                    for (int k = 0; k < K; k++)
                    {
                        var ch = _p.Channels[k];
                        bool qs = _quasiStatic[k];
                        double w0 = RateAt(k, i, 0, I, qs ? ctx.InstantIntensity[i] : 0), w1 = RateAt(k, i + 1, 0, I1, qs ? ctx.InstantIntensity[i + 1] : 0);
                        double left = Math.Max(0, ch.DensityM3 - ionised[k]);
                        double next = ch.DensityM3 - left * Math.Exp(-0.5 * (w0 + w1) * dt);
                        dIon += next - ionised[k]; ionised[k] = Math.Min(ch.DensityM3, next);
                    }
                    double a = 0.5 * (a0 + (_p.Avalanche ? _sigma * I1 / _uMean : 0)) - tauLoss, x = a * dt;
                    double e = Math.Exp(x), big = Math.Abs(x) < 1e-8 ? dt : (e - 1) / a;
                    r += 0.5 * dIon;
                    r = r * e / (1 + beta * r * big);
                    r = Math.Max(0, r + 0.5 * dIon);
                    if (r > peak) peak = r;
                }
            }
            Keep(r, 0, 0, 0, ionised, 0);
            FinalIonised = ionised;
            return peak;
        }

        /// <summary>Classical RK4 between the samples (<see cref="RateSystem.Rk4Interval"/>). rho[i] is the state at t_i, the ionisation power at
        /// sample i is evaluated from that state with the drive of sample i (as on the Euler path). Returns the peak density at the samples.</summary>
        public double Rk4(double[] rho, double[] lossWPerM3, double[] driftDeficit, double[] lossQuasiStaticWPerM3)
        {
            var ctx = _ctx; int n = ctx.N, K = _k;
            var y = new double[StateCount];
            var w = new RateScratch(StateCount);
            y[0] = InitialElectrons;
            Depleted(y, 1);
            if (_neg >= 0) y[_neg] = InitialNegative;
            double peakNeg = _neg >= 0 ? y[_neg] : 0;
            if (_hole >= 0) y[_hole] = InitialHoles;
            if (_u >= 0) y[_u] = Carried != null ? Carried[PlasmaPersistence.Energy] : 1.5 * KB * _p.ElectronTemperature.LatticeTemperatureK * y[0];
            double peakHole = _hole >= 0 ? y[_hole] : 0, peakTe = _u >= 0 ? _p.ElectronTemperature.LatticeTemperatureK : 0;
            double[] gIon = null, gAval = null;
            if (_pops != null)
            {
                foreach (var r in _pops) Array.Copy(r.Model.InitialM3, 0, y, r.Offset, r.StateCount);
                if (_held >= 0 && Carried != null)
                {
                    y[_held] = Carried[PlasmaPersistence.Depletion + K];
                    Array.Copy(Carried, PlasmaPersistence.Depletion + K + 1, y, 1 + K + ExtraStates, _popStates);
                }
                gIon = new double[n]; gAval = new double[n];
            }
            double peak = y[0];
            for (int i = 0; i < n; i++)
            {
                double I = ctx.Intensity[i], loss = 0, gen = 0;
                for (int k = 0; k < K; k++)
                {
                    bool quasiStatic = _quasiStatic[k];
                    double avail = Available(k, y, 1);
                    double g = RateAt(k, i, 0, I, quasiStatic ? ctx.InstantIntensity[i] : 0) * avail;
                    gen += g;
                    Book(k, i, g, avail, quasiStatic, I, ref loss, driftDeficit, lossQuasiStaticWPerM3);
                }
                double te = 0, nu = 1 / _p.CollisionTimeS;
                if (_u >= 0) nu = Electrons(i, 0, y[0], I, y[_u], out te);
                double aval = _p.Avalanche ? _sigma * I / _uMean * y[0] : 0;
                if (_avalancheShare != 1) aval *= _avalancheShare;
                double drudePart = aval;
                if (Extras != null)
                {
                    if (Extras.RhoHole != null) Extras.RhoHole[i] = _hole >= 0 ? y[_hole] : 0;
                    if (Extras.Te != null) Extras.Te[i] = te;
                    if (Extras.Nu != null) Extras.Nu[i] = nu;
                }
                if (te > peakTe) peakTe = te;
                if (_hooks != null)
                {
                    aval = _hooks.Avalanche(i, 0, y[0], I, _checkAvalanche, out double fieldPart);
                    if (fieldPart > 0) loss += fieldPart * _uMean;
                    drudePart = aval - fieldPart;
                }
                if (AvalancheDrudeWPerM3 != null) AvalancheDrudeWPerM3[i] = drudePart * _uMean;
                rho[i] = y[0]; lossWPerM3[i] = loss;
                if (_pops != null) { gIon[i] = gen; gAval[i] = aval; foreach (var r in _pops) r.Record(i, y); }
                if (i + 1 < n) RateSystem.Rk4Interval(this, i, ctx.T[i + 1] - ctx.T[i], y, w);
                if (y[0] > peak) peak = y[0];
                if (_neg >= 0 && y[_neg] > peakNeg) peakNeg = y[_neg];
                if (_hole >= 0 && y[_hole] > peakHole) peakHole = y[_hole];
            }
            PeakNegativeIonM3 = peakNeg; PeakHoleM3 = peakHole;
            if (_u >= 0 && Extras != null) { Extras.PeakTe = peakTe; Extras.EnergyEndJPerM3 = y[_u]; Extras.HeatJPerM3 = y[_u + 1]; }
            Finish();
            Keep(y[0], _neg >= 0 ? y[_neg] : 0, _hole >= 0 ? y[_hole] : 0, _u >= 0 ? y[_u] : 0, y, 1);
            FinalIonised = new double[K];
            Array.Copy(y, 1, FinalIonised, 0, K);
            if (_pops != null) Populations = _pops.Select(r => r.Finish(rho, gIon, gAval)).ToArray();
            return peak;
        }

        private double Drive(double[] a, int i, double s) => i + 1 < a.Length && s > 0 ? a[i] + s * (a[i + 1] - a[i]) : a[i];

        public void Derivative(int i, double s, double[] y, double[] dy)
        {
            double I = Drive(_ctx.Intensity, i, s);
            double iInst = _ctx.InstantIntensity != null ? Drive(_ctx.InstantIntensity, i, s) : 0;
            double r = y[0], gen = 0, rn = _neg >= 0 ? y[_neg] : 0, pos = _hole >= 0 ? y[_hole] : r + rn;
            for (int k = 0; k < _k; k++)
            {
                double g = RateAt(k, i, s, I, iInst) * Available(k, y, 1);
                dy[1 + k] = g; gen += g;
            }
            double te = 0, nu = 1 / _p.CollisionTimeS, sigma = _sigma;
            if (_u >= 0)
            {
                nu = Electrons(i, s, r, I, y[_u], out te);
                if (_hooks != null && _hooks.HasCollisionRate) sigma = _p.AvalancheCrossSection(_ctx.Omega0, _n0, 1 / nu);
            }
            double fieldPart = 0;
            double aval = _hooks == null ? (_p.Avalanche ? sigma * I / _uMean * r : 0) : _hooks.Avalanche(i, s, r, I, false, out fieldPart);
            if (_avalancheShare != 1 && _hooks == null) aval *= _avalancheShare;
            double rec = _hooks == null ? Recombination(r, pos) : _hooks.Recombination(i, s, r, I, _hooks.NeedsNeutralsLeft ? NeutralsLeft(y, 1) : 0, rn, _hole >= 0 ? pos : double.NaN);
            // lost: electrons per second and volume (pair recombination, trapping of the electron alone, attachment)
            double lost = rec;
            if (_hole >= 0)
            {
                lost += Loss(r, _p.ElectronTrappingTimeS);
                dy[_hole] = gen + aval - rec - Loss(y[_hole], _p.HoleTrappingTimeS);
            }
            if (_neg >= 0) { lost += _p.AttachmentRatePerS * r; dy[_neg] = NegativeIonRate(r, rn); }
            if (_u >= 0)
            {
                var t = _p.ElectronTemperature;
                double relax = 1.5 * KB * r * (te - t.LatticeTemperatureK) / t.ElectronPhononTimeS;
                dy[_u + 1] = relax;
                dy[_u] = HeatingPerElectron(nu) * r * I - relax - _uMean * (aval - fieldPart) - 1.5 * KB * te * lost + 1.5 * KB * t.BirthTemperatureK * gen;
            }
            double add = 0;
            if (_pops != null) foreach (var p in _pops) add += p.Derivative(i, s, y, p.Offset, r, gen, aval, dy);
            // an electron a population takes carries its (3/2) kB Te with it; one it gives back arrives at the birth temperature
            if (_u >= 0 && add != 0) dy[_u] += 1.5 * KB * (add < 0 ? te : _p.ElectronTemperature.BirthTemperatureK) * add;
            if (_held >= 0) dy[_held] = -add;
            dy[0] = gen + aval - lost + add;
        }

        public double MaxRate(int i, double[] y)
        {
            int j = Math.Min(i + 1, _ctx.N - 1);
            double I = Math.Max(_ctx.Intensity[i], _ctx.Intensity[j]);
            double iInst = _ctx.InstantIntensity != null ? Math.Max(_ctx.InstantIntensity[i], _ctx.InstantIntensity[j]) : 0;
            // depletion relaxes ionised_k at W_k; the density grows at the avalanche rate and relaxes at 1/tau + 2 beta rho (the rates are
            // monotonic in the intensity, so the larger end of the interval bounds them)
            double max = 0;
            for (int k = 0; k < _k; k++)
            {
                double w = _user != null && _user[k] != null ? Math.Max(_user[k][i], _user[k][j])
                    : _yi[k] != null ? _yi[k].Rate(I) * YudinIvanovRate.Shape(_yi[k].B(I), 0)
                    : _oriented[k] ? Math.Max(_p.Channels[k].Rate.StaticRate(Field(iInst)), _p.Channels[k].Rate.StaticRate(-Field(iInst)))
                    : Rate(k, I, iInst);
                max = Math.Max(max, w);
            }
            double rhoRate, sig = _sigma, extra = 0;
            if (_u >= 0)
            {
                // the energy relaxes at 1 / tau_eph; a collision rate that depends on Te also feeds it back (a difference quotient)
                double r1 = Math.Max(0, y[0]), nu = Electrons(i, 0, r1, I, y[_u], out _);
                extra = 1 / _p.ElectronTemperature.ElectronPhononTimeS;
                if (_hooks != null && _hooks.HasCollisionRate)
                {
                    sig = _p.AvalancheCrossSection(_ctx.Omega0, _n0, 1 / nu);
                    double du = Math.Max(y[_u] * 1e-6, 1e-12);
                    if (r1 > 0) extra += Math.Abs(HeatingPerElectron(Electrons(i, 0, r1, I, y[_u] + du, out _)) - HeatingPerElectron(nu)) * r1 * I / du;
                    Electrons(i, 0, r1, I, y[_u], out _);
                }
            }
            if (_hole >= 0)
                extra += (double.IsInfinity(_p.ElectronTrappingTimeS) ? 0 : 1 / _p.ElectronTrappingTimeS) + (double.IsInfinity(_p.HoleTrappingTimeS) ? 0 : 1 / _p.HoleTrappingTimeS) + _p.RecombinationBetaM3PerS * Math.Max(0, y[_hole]);
            if (_hooks == null) rhoRate = (_p.Avalanche ? sig * I / _uMean : 0) + (double.IsInfinity(_p.RecombinationTimeS) ? 0 : 1 / _p.RecombinationTimeS) + 2 * _p.RecombinationBetaM3PerS * Math.Max(0, y[0]);
            else
            {
                // user rates: |d(A - R)/d rho| at both ends of the interval (a difference quotient; exact for rates linear in rho)
                double nLeft = _hooks.NeedsNeutralsLeft ? NeutralsLeft(y, 1) : 0, r0 = Math.Max(0, y[0]);
                double rn0 = _neg >= 0 ? y[_neg] : 0;
                double rh0 = _hole >= 0 ? y[_hole] : double.NaN;
                rhoRate = Math.Max(_hooks.RhoRateBound(i, 0, r0, _ctx.Intensity[i], nLeft, rn0, rh0), _hooks.RhoRateBound(i, 1, r0, _ctx.Intensity[j], nLeft, rn0, rh0));
            }
            rhoRate += extra;
            if (_neg >= 0)
                rhoRate += _p.AttachmentRatePerS + (_p.RecombinationBetaM3PerS + _p.IonIonRecombinationM3PerS) * (Math.Max(0, y[0]) + 2 * Math.Max(0, y[_neg]));
            if (_pops != null)
                foreach (var p in _pops)
                    rhoRate += Math.Max(p.RateBound(i, 0, y, p.Offset, y[0], 0, 0), p.RateBound(j, 0, y, p.Offset, y[0], 0, 0)) + p.RhoBound(i, y, p.Offset, Math.Max(0, y[0]));
            return max + rhoRate;
        }

        /// <summary>Brings the plasma states back into their physical range; population states are left as they are (they need not be densities).</summary>
        public void Clamp(double[] y)
        {
            y[0] = Math.Max(0, y[0]);
            if (_neg >= 0) y[_neg] = Math.Max(0, y[_neg]);
            if (_hole >= 0) y[_hole] = Math.Max(0, y[_hole]);
            if (_u >= 0) y[_u] = Math.Max(0, y[_u]);
            for (int k = 0; k < _k; k++) y[1 + k] = Math.Min(Ceiling(k, y, 1), Math.Max(0, y[1 + k]));
        }
    }
}
