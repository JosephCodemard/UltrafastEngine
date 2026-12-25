// NonlinearProblem.cs -- the shared set-up of the nonlinear validation levels of the coatings plugin (work package K9): a stack with n2 per layer and
// optional free carriers, a pulse on an envelope grid, the Level 1 prediction from the core weights, and the common read-outs (B at the peak, centroid shift).
//
// Main classes
//   EnvelopeGrid    uniform time grid t_j = T0 + j dt with offsets Omega_k (FFT order); Spectrum(a) = sum_j a_j e^{i Omega t_j} dt, Time(S) its inverse.
//   CarrierSpec     free carriers of one material: field ionisation W(I_loc) (rho_n - rho) with W = sigma_K I^K or the Keldysh rate, avalanche, recombination
//                   (Step: the exact exponential step), Drude index (core PlasmaResponse), ionisation loss.
//   NonlinearProblem  NonlinearProblem.FromJson(req, freeze, fdtdPointsPerWavelength): stack, carrier omega_c, n2 per layer, carriers, grid and incident envelope a(t)
//                   (|a|^2 = incident intensity, W/m^2); Linear(a) applies r(omega); Level1() -> NonlinearOutput; Level15(instantaneous) -> NonlinearOutput
//                   (the Kerr of Level 1, the carriers of the time-resolved internal field: core CoatingCarrierResponse, WP B3b);
//                   ValidityNumbers() -> (chi, gdBandS, tauTlS, x) of the pulse on the stack (core CoatingTimeScale).
//                   Time-dependent layers (override rules with "layer" that read t, t_lab, a signal of time or a timeDependent model function): TimeLayers
//                   (mask), LayerIndexChange(t) -> Delta n_j(t) + i Delta k_j(t) per layer at the carrier (user code: once, on the calling thread),
//                   LayerModulation(a, instantaneous, o) -> the term of Levels 1 and 1.5 (core CoatingLayerModulation): the change at the window
//                   centre (t_lab = ArrivalS) exactly through the transfer matrix, the change across the pulse at first order.
//   NonlinearOutput the reflected envelope and the numbers every level reports; BAtPeak(nl, lin), CentroidShift(nl, lin).
//
// Conventions: E = Re{E0 a(t) e^{-i omega_c t}}, I = (1/2) n0 eps0 c |E0 a|^2 = |a|^2; exp(-i omega t) as the core ThinFilm; a positive d(phase)/d(omega) is a delay.
// Docs: docs/plugins/coatings.md#validation-levels-2-and-3.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    /// <summary>A uniform envelope time grid with the continuous-transform convention S(Omega) = int a(t) e^{i Omega t} dt.</summary>
    public sealed class EnvelopeGrid
    {
        public int N { get; }
        public double Dt { get; }
        public double T0 { get; }
        public double[] T { get; }
        /// <summary>Frequency offsets from the carrier (rad/s), FFT order.</summary>
        public double[] Omega { get; }

        public EnvelopeGrid(int n, double dt)
        {
            N = n; Dt = dt; T0 = -(n / 2) * dt;
            T = new double[n]; Omega = new double[n];
            for (int j = 0; j < n; j++) { T[j] = T0 + j * dt; Omega[j] = 2 * Math.PI * (j < n / 2 ? j : j - n) / (n * dt); }
        }

        public Complex[] Spectrum(Complex[] a)
        {
            var x = ComplexFft.Inverse(a);
            for (int k = 0; k < N; k++) x[k] *= N * Dt * Complex.Exp(Complex.ImaginaryOne * Omega[k] * T0);
            return x;
        }

        public Complex[] Time(Complex[] s)
        {
            var y = new Complex[N];
            for (int k = 0; k < N; k++) y[k] = s[k] * Complex.Exp(-Complex.ImaginaryOne * Omega[k] * T0);
            y = ComplexFft.Forward(y);
            for (int j = 0; j < N; j++) y[j] /= N * Dt;
            return y;
        }
    }

    /// <summary>Free carriers in the layers of one material: d rho / dt = W(I_loc) (rho_n - rho) + (sigma_av I_loc / U) rho - rho / tau_r, Drude index of
    /// the core <see cref="PlasmaResponse"/> (effective mass, collision time), and the ionisation energy U taken from the field. Level 1
    /// uses the undepleted multiphoton rate only (<see cref="Rate(double)"/>); Levels 2 and 3 take the whole equation.</summary>
    public sealed class CarrierSpec
    {
        public string Material;
        public bool[] Layer;
        public int K;
        public double SigmaK, NeutralDensityM3, EffectiveMass = 1, CollisionTimeS = double.PositiveInfinity;
        public PlasmaResponse Plasma;
        public double RecombinationS = double.PositiveInfinity;
        public bool Avalanche, Depletion = true, Keldysh;
        /// <summary>The field-ionisation rate per neutral of each carrier layer (null outside them); its EnergyJ is the energy U of one ionisation.</summary>
        public IIonizationRate[] LayerRate;
        /// <summary>sigma_av / U (m^2 / J) of each carrier layer, 0 without avalanche.</summary>
        public double[] AvalanchePerJ;

        /// <summary>One time step at the mean field-ionisation rate wm (1/s per neutral) and mean avalanche rate am (1/s): the exact solution of
        /// d rho / dt = wm (rho_n - rho) + am rho - rho / tau_r for constant wm and am (without depletion the source is wm rho_n). <c>generated</c> is
        /// the density made by field ionisation in the step (m^-3).</summary>
        public (double rho, double generated) Step(double rho, double wm, double am, double dt)
        {
            double loss = double.IsInfinity(RecombinationS) ? 0 : 1 / RecombinationS;
            double k = (Depletion ? wm : 0) - am + loss, x = k * dt;
            double phi = Math.Abs(x) < 1e-7 ? dt * (1 - 0.5 * x) : (1 - Math.Exp(-x)) / k;
            double next = rho * Math.Exp(-x) + wm * NeutralDensityM3 * phi;
            double made = am == 0 && loss == 0 ? next - rho : wm * (Depletion ? NeutralDensityM3 - 0.5 * (rho + next) : NeutralDensityM3) * dt;
            return (next, made);
        }

        /// <summary>One step of an FDTD node of carrier layer <paramref name="layer"/> at the local intensity i: the new density, the density made by field
        /// ionisation and the power density (W/m^3) the field loses to it, U W (rho_n - rho) (without depletion U W rho_n).</summary>
        public (double rho, double generated, double lossWPerM3) NodeStep(int layer, double rho, double i, double dt)
        {
            double w = LayerRate[layer].Rate(i);
            var (next, made) = Step(rho, w, AvalanchePerJ[layer] * i, dt);
            return (next, made, LayerRate[layer].EnergyJ * w * (Depletion ? Math.Max(0, NeutralDensityM3 - next) : NeutralDensityM3));
        }

        /// <summary>Generation rate (1/(m^3 s)) at local intensity i (W/m^2).</summary>
        public double Rate(double i) => SigmaK * NeutralDensityM3 * Math.Pow(Math.Max(0, i), K);
        /// <summary>Imaginary index of the ionisation loss at local intensity i: K hbar omega sigma_K rho_n i^(K-1) / (2 k0).</summary>
        public double IonisationIm(double i, double omegaC) => K * PlasmaResponse.RateConstants.HbarJS * omegaC * SigmaK * NeutralDensityM3 * Math.Pow(Math.Max(0, i), K - 1) / (2 * omegaC / PhysicalConstants.SpeedOfLightMPerS);
    }

    /// <summary>The reflected envelope of one level and its numbers.</summary>
    public sealed class NonlinearOutput
    {
        public string Level;
        public Complex[] Reflected;
        /// <summary>The linear reflection the nonlinear phase is measured against: the transfer matrix (Levels 1, 2) or the linear run of the same
        /// FDTD lattice (Level 3, so that the discretisation error of the linear reflection does not enter B).</summary>
        public Complex[] Reference;
        public double Seconds;
        public double AbsorbedFraction = double.NaN;
        /// <summary>With two polarisations: <see cref="Reflected"/> and <see cref="Reference"/> are the s component, these the p component; null otherwise.</summary>
        public Complex[] ReflectedP, ReferenceP;
        /// <summary>The vector FDTD only: the envelopes at the substrate probe (s or the one component, and p with two) and those of its linear run.</summary>
        public Complex[] Transmitted, TransmittedP, TransmittedReference, TransmittedReferenceP;
        /// <summary>Level 3 with chi2: the envelopes around twice the carrier, reflected (s, p) and into the substrate (s, p), on the same grid and with the same
        /// normalisation as <see cref="Reflected"/>; null otherwise.</summary>
        public Complex[] ShReflectedS, ShReflectedP, ShTransmittedS, ShTransmittedP;
        public Dictionary<string, double> Values = new Dictionary<string, double>();
    }

    public sealed class NonlinearProblem
    {
        public const double C = PhysicalConstants.SpeedOfLightMPerS;
        public Stack Stack;
        public double OmegaC, ThetaRad;
        public bool IsP;
        /// <summary>The unit Jones vector of the incident light (request key polarization); (1, 0) or (0, 1) for pol "s" or "p".</summary>
        public Complex PolS = 1, PolP = 0;
        public bool TwoPolarisations => PolS != Complex.Zero && PolP != Complex.Zero;
        public double[] N2;
        /// <summary>n4 per layer (m^4/W^2), or null.</summary>
        public double[] N4;
        /// <summary>The delayed share fR of n2 and its response per layer, or null.</summary>
        public double[] RamanFraction;
        public IDelayedResponse[] Raman;
        /// <summary>Standalone K-photon absorption, or null.</summary>
        public CoatingMultiphoton Multiphoton;
        /// <summary>What only Level 2 models in this request (n4, Raman, K-photon absorption, the Keldysh rate, two polarisations), or null.</summary>
        public string LevelTwoOnly
        {
            get
            {
                string l = FilmLawsOnly;
                if (TwoPolarisations) l = (l == null ? "" : l + ", ") + "two polarisations";
                return l;
            }
        }

        /// <summary>The film laws and rates that neither Level 1 nor Level 3 of this plugin has, or null.</summary>
        public string FilmLawsOnly
        {
            get
            {
                var l = new List<string>();
                if (N4 != null && N4.Any(x => x != 0)) l.Add("n4M4PerW2");
                if (RamanFraction != null && RamanFraction.Any(x => x != 0)) l.Add("raman");
                if (Multiphoton != null) l.Add("multiphotonAbsorption");
                if (Carriers != null && Carriers.Keldysh) l.Add("carriers.rate \"keldysh\"");
                return l.Count == 0 ? null : string.Join(", ", l);
            }
        }
        public CarrierSpec Carriers;
        /// <summary>The film chi2 (Level 3), or null.</summary>
        public CoatingChi2Spec Chi2;
        /// <summary>With the request key <c>dispersive</c> (Level 3): the Lorentz fit of each layer (the layers of <see cref="Stack"/> then carry it); null otherwise.</summary>
        public LorentzModel[] LayerFits;
        public EnvelopeGrid Grid;
        /// <summary>Incident envelope at the top surface, |a|^2 in W/m^2.</summary>
        public Complex[] Incident;
        public double PeakIntensityWM2, DurationFwhmS;
        /// <summary>FDTD lattice: time step = optical period / points per wavelength; envelope step = Q time steps.</summary>
        public int PointsPerWavelength, Q;
        public List<string> Notes = new List<string>();
        public List<string> Warnings = new List<string>();
        /// <summary>The layers whose index changes in time (layer override rules that read time), or null; <see cref="ArrivalS"/>: the lab time of
        /// the pulse centre at the stack (request key arrivalS, default 0): t_lab = t + ArrivalS, t the envelope time (0 at the centre of the grid).</summary>
        public bool[] TimeLayers;
        public double ArrivalS;
        /// <summary>The populations of the layers (override rules with property "population"; core Physics/CoatingPopulationResponse.cs), or null.</summary>
        public List<CoatingPopulation> Populations;
        /// <summary>The layers as the rules made them (before the carrier freeze): the time-dependent index models.</summary>
        private List<FilmLayer> _timeLayers;

        public double LambdaC => 2 * Math.PI * C / OmegaC;

        /// <summary>
        /// Reads {stack, wavelengthM, aoiDeg = 0, pol = "s", n2M2PerW: {name: value}, carriers: {material, order, sigmaK, neutralDensityM3, effectiveMass = 1,
        /// collisionTimeS = inf}, pulse: {shape = "gaussian" | "sech2", durationFwhmFs, peakIntensityWM2, gddFs2 = 0}, grid: {windowFs, points}, pointsPerWavelength = 96}.
        /// With <paramref name="freeze"/> every material becomes a constant index at the carrier (what the FDTD uses), so all levels see the same stack.
        /// </summary>
        public static NonlinearProblem FromJson(JsonObject req, bool freeze)
        {
            var p = new NonlinearProblem();
            var stackJson = req.GetObject("stack");
            var perturbation = Stack.Perturbation(req, stackJson, allowTime: true, allowPopulation: true);
            p.Stack = Stack.FromJson(stackJson, "stack", perturbation);
            p.TimeLayers = CoatingLayerModulation.TimeVaryingLayers(p.Stack.Layers);
            if (p.TimeLayers != null) p._timeLayers = p.Stack.Layers.ToList();
            p.ArrivalS = req.GetDouble("arrivalS", 0);
            double lam = req.GetRequiredDouble("wavelengthM", "nonlinear coating request");
            if (!(lam > 0)) throw new JsonException("wavelengthM must be > 0 (the carrier wavelength, m).");
            p.OmegaC = 2 * Math.PI * C / lam;
            p.ThetaRad = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            string pol = req.GetString("pol", "s").ToLowerInvariant();
            if (pol != "s" && pol != "p") throw new JsonException("pol must be \"s\" or \"p\" for the nonlinear levels.");
            p.IsP = pol == "p";
            var jv = req.GetObject("polarization");
            if (jv != null) p.ReadPolarisation(jv);
            else { p.PolS = p.IsP ? 0 : 1; p.PolP = p.IsP ? 1 : 0; }
            bool dispersive = freeze && req.GetBool("dispersive", false);
            if (freeze)
            {
                Material F(Material m, string what)
                {
                    var nc = ThinFilm.ComplexIndex(m, p.OmegaC);
                    if (Math.Abs(nc.Imaginary) > 1e-12) throw new JsonException("the FDTD takes lossless layers: " + what + " (" + m.Name + ") has k = " + nc.Imaginary.ToString("G3", CultureInfo.InvariantCulture) + " at the carrier.");
                    var c = Stack.Constant(nc.Real, 0, m.Name); c.N2 = m.N2; return c;
                }
                bool disp = false;
                var cache = new Dictionary<Material, Material>();
                Material G(Material m, string what) { if (!cache.TryGetValue(m, out var c)) { c = F(m, what); cache[m] = c; if (!(m.Index is ConstantIndex)) disp = true; } return c; }
                p.Stack = new Stack
                {
                    Incident = G(p.Stack.Incident, "the incident medium"), Substrate = G(p.Stack.Substrate, "the substrate"), LayerNames = p.Stack.LayerNames,
                    Layers = p.Stack.Layers.Select((l, i) => dispersive ? l : new FilmLayer { Material = G(l.Material, "layer " + i), ThicknessM = l.ThicknessM }).ToList()
                };
                if (disp) p.Notes.Add(dispersive ? "the incident medium and the substrate are taken at their carrier index (no dispersion there)"
                    : "materials are taken at their carrier index (no dispersion inside the layers), the same stack for every level");
            }
            p.N2 = LayerN2(p.Stack, req.GetObject("n2M2PerW"), p.Notes);
            if (perturbation != null && perturbation.PopulationRules.Count > 0) p.Populations = BuildPopulations(perturbation.PopulationRules, p.Stack, p.OmegaC);
            var c0 = req.GetObject("carriers");
            if (c0 != null) p.Carriers = ReadCarriers(c0, p.Stack, p.OmegaC, p.Notes);
            p.ReadFilmLaws(req);
            var chi2 = req.GetObject("chi2");
            if (chi2 != null) p.Chi2 = CoatingChi2Spec.FromJson(chi2, p.Stack.LayerNames, MaterialNames(p.Stack), "chi2");
            p.PointsPerWavelength = req.GetInt("pointsPerWavelength", 96);
            if (p.PointsPerWavelength < 16) throw new JsonException("pointsPerWavelength must be >= 16.");
            p.BuildPulse(req.GetObject("pulse") ?? throw new JsonException("the request needs \"pulse\": {durationFwhmFs, peakIntensityWM2, shape, gddFs2}."), req.GetObject("grid"));
            if (dispersive) p.FitLayers(req.GetInt("lorentzPoles", 2));
            return p;
        }

        /// <summary>The largest |n_fit - n| a Lorentz fit may leave.</summary>
        public const double MaxDispersionFitError = 1e-4;

        /// <summary>The band the dispersive layers are fitted over: the incident spectrum above 1e-4 of its peak, widened by its own width on each side.</summary>
        public (double lo, double hi) FitBand()
        {
            var s = IncidentSpectrum(); double mx = s.Max();
            var on = Grid.Omega.Where((o, k) => s[k] > 1e-4 * mx).ToArray();
            double lo = on.Min(), hi = on.Max(), width = hi - lo;
            return (Math.Max(0.3 * OmegaC, OmegaC + lo - width), Math.Min(2 * OmegaC, OmegaC + hi + width));
        }

        private void FitLayers(int poles)
        {
            if (poles < 1 || poles > 4) throw new JsonException("lorentzPoles must be 1 to 4");
            if (TimeLayers != null || Populations != null) throw new JsonException("dispersive Level 3 takes static layers and no populations; use Level 2 (coatings.nonlinear_tmm)");
            var (lo, hi) = FitBand();
            var done = new Dictionary<Material, (Material m, LorentzModel fit)>();
            LayerFits = new LorentzModel[Stack.Layers.Count];
            var layers = new List<FilmLayer>();
            for (int l = 0; l < Stack.Layers.Count; l++)
            {
                var m = Stack.Layers[l].Material;
                if (!done.TryGetValue(m, out var d))
                {
                    var fit = LorentzModel.Fit(m, lo, hi, poles, 10 * OmegaC);
                    if (!(fit.MaxIndexError <= MaxDispersionFitError))
                        throw new JsonException(string.Format(CultureInfo.InvariantCulture, "layer {0}: a {1}-pole Lorentz fit of {2} misses the catalogue index by {3:G2} over the pulse band; raise lorentzPoles or narrow the band (shorter window)", l, poles, m.Name, fit.MaxIndexError));
                    d = (new Material { Name = m.Name, Index = fit, Attenuation = fit.Poles.Any(q => q.GammaRadPerS > 0) ? fit : null, N2 = m.N2 }, fit);
                    done[m] = d;
                }
                LayerFits[l] = d.fit;
                layers.Add(new FilmLayer { Material = d.m, ThicknessM = Stack.Layers[l].ThicknessM });
            }
            Stack = new Stack { Incident = Stack.Incident, Substrate = Stack.Substrate, LayerNames = Stack.LayerNames, Layers = layers };
        }

        /// <summary>{"s": [re, im], "p": [re, im]}, normalised; a single component is the same as pol "s" or "p".</summary>
        private void ReadPolarisation(JsonObject o)
        {
            Complex Read(string key)
            {
                if (!o.Has(key)) return 0;
                var v = o.GetDoubleArray(key);
                if (v == null || v.Length != 2) throw new JsonException("polarization." + key + " must be [re, im]");
                return new Complex(v[0], v[1]);
            }
            var s = Read("s"); var q = Read("p");
            double norm = Math.Sqrt(s.Magnitude * s.Magnitude + q.Magnitude * q.Magnitude);
            if (!(norm > 0)) throw new JsonException("polarization needs a non-zero \"s\" or \"p\": {\"s\": [re, im], \"p\": [re, im]}");
            if (q == Complex.Zero) { PolS = 1; PolP = 0; IsP = false; }
            else if (s == Complex.Zero) { PolS = 0; PolP = 1; IsP = true; }
            else { PolS = s / norm; PolP = q / norm; IsP = false; }
        }

        private void ReadFilmLaws(JsonObject req)
        {
            var f = new FilmStack { Incident = Stack.Incident, Substrate = Stack.Substrate, LayerNames = Stack.LayerNames, Layers = Stack.Layers };
            if (req.Has("n4M4PerW2")) N4 = CoatingFilmLaws.LayerValues(f, req["n4M4PerW2"], "n4M4PerW2");
            var raman = req.GetObject("raman");
            if (raman != null)
            {
                var reg = ModelRegistry.CreateDefault();
                (RamanFraction, Raman) = CoatingFilmLaws.Raman(f, raman,
                    o => reg.Create<IDelayedResponse>("delayedResponse", ModelSpec.FromJson(o, ModelSource.SystemData, "raman")), "raman");
            }
            var mpa = req.GetObject("multiphotonAbsorption");
            if (mpa != null) Multiphoton = CoatingFilmLaws.Multiphoton(f, mpa, "multiphotonAbsorption");
        }

        /// <summary>The populations of a request's layer rules, as the core engine builds them for a mirror: one response per rule, layers selected like a layer
        /// rule's; a population coupled to the plasma is refused (the free carriers of a layer take no coupled populations); labels and state names are unique.</summary>
        private static List<CoatingPopulation> BuildPopulations(IReadOnlyList<OverrideRule> rules, Stack stack, double omegaC)
        {
            var list = new List<CoatingPopulation>();
            var labels = new HashSet<string>(StringComparer.Ordinal); var states = new HashSet<string>(StringComparer.Ordinal);
            var reg = ModelRegistry.CreateDefault();
            foreach (var r in rules)
            {
                var model = PopulationModel.Create(r, reg, name => name);
                if (model.CouplesToPlasma)
                    throw new ModelException(model.Origin + ": population \"" + model.Label + "\" couples to the plasma (\"couplesTo\": \"plasma\"); Levels 2 and 3 of the coatings plugin take no coupled populations (the engine's mirror coating takes them at Level 1.5 together with its carriers). Remove couplesTo (the population then reads the layer's intensity and sets its index only).");
                if (!labels.Add(model.Label)) throw new ModelException(model.Origin + ": the stack already has a population labelled \"" + model.Label + "\"; give each population its own \"label\".");
                foreach (var sn in model.StateNames)
                    if (!states.Add(sn)) throw new ModelException(model.Origin + ": state \"" + sn + "\" is already a state of another population of the stack; state names must be unique within a coating.");
                var layers = FilmLayerSelector.Select(stack.LayerNames, MaterialNames(stack), r.Layer, "the stack", "population layer");
                if (!layers.Any(b => b)) throw new ModelException(model.Origin + ": the population's layer selects no layer. " + FilmLayerSelector.Describe(stack.LayerNames, MaterialNames(stack)));
                int first = Array.IndexOf(layers, true);
                list.Add(new CoatingPopulation { Response = new PopulationResponse(model, stack.Layers[first].Material.IndexAt(omegaC)) { KeyByDepth = true }, Layers = layers });
            }
            return list;
        }

        private static double[] LayerN2(Stack s, JsonObject map, List<string> notes)
        {
            var n2 = new double[s.Layers.Count]; var unset = new List<string>();
            for (int l = 0; l < n2.Length; l++)
            {
                string name = s.LayerNames[l], mat = s.Layers[l].Material.Name;
                string key = map == null ? null : FilmLayerSelector.FindKey(s.LayerNames, MaterialNames(s), l, map.Keys);
                if (key != null) n2[l] = map.GetDouble(key, 0);
                else { n2[l] = s.Layers[l].Material.N2; if (n2[l] == 0 && !unset.Contains(mat ?? name)) unset.Add(mat ?? name); }
            }
            if (unset.Count > 0) notes.Add("n2 = 0 for " + string.Join(", ", unset) + " (no n2M2PerW entry and catalogue n2 0)");
            return n2;
        }

        /// <summary>Delta n_j(t) + i Delta k_j(t) of every time-dependent layer at the carrier: the layer's value at the times <paramref name="t"/>
        /// (t_lab = t + <see cref="ArrivalS"/>) minus its value at the reference t = 0, t_lab = 0 that the stack holds (core
        /// <see cref="CoatingLayerModulation.Evaluate"/>); null for the other layers and for a layer whose change is 0 at every time; null when none
        /// changes. Runs user code: call it once per level on the calling thread, before any parallel loop.</summary>
        public Complex[][] LayerIndexChange(double[] t)
        {
            if (TimeLayers == null) return null;
            int n = t.Length;
            var tl = new double[n]; for (int i = 0; i < n; i++) tl[i] = t[i] + ArrivalS;
            var res = new Complex[TimeLayers.Length][]; var done = new Dictionary<Material, Complex[]>(); bool any = false;
            for (int l = 0; l < res.Length; l++)
            {
                if (!TimeLayers[l]) continue;
                var m = _timeLayers[l].Material;
                if (!done.TryGetValue(m, out var dn))
                {
                    var re = new double[n]; var im = new double[n];
                    CoatingLayerModulation.Evaluate(m, OmegaC, t, tl, re, im);
                    dn = null;
                    for (int i = 0; i < n && dn == null; i++)
                        if (re[i] != 0 || im[i] != 0) { dn = new Complex[n]; for (int k = 0; k < n; k++) dn[k] = new Complex(re[k], im[k]); }
                    done[m] = dn;
                }
                res[l] = dn; any |= dn != null;
            }
            return any ? res : null;
        }

        /// <summary>The carrier index n_j of a layer (the static stack at the reference time).</summary>
        public double LayerIndexAtCarrier(int l) => Stack.Layers[l].Material.IndexAt(OmegaC);

        /// <summary>
        /// The time-dependent layers as the first-order term of Level 1.5 (every frequency's field; <paramref name="instantaneous"/>: the carrier standing
        /// wave, Level 1) on the envelope <paramref name="a"/> before r(omega), as a core mirror runs it (core CoatingNonlinearSegment.RunTimeVarying): the
        /// change present at the centre of the window (t = 0, t_lab = <see cref="ArrivalS"/>) exactly, through the transfer matrix of the stack of that
        /// moment (core <see cref="CoatingLayerModulation.StaticChange"/>); the change from there as d eps_j(t) = (N_j + Delta N_j)^2 - N_j^2 with the complex
        /// index N_j of that stack in the first-order reflection formula (core <see cref="CoatingLayerModulation.Run(CoatingDepthFields, Complex[], double[], double, Complex[][], Complex[])"/>). <paramref name="a"/> itself when no
        /// layer changes in time.
        /// </summary>
        public Complex[] LayerModulation(Complex[] a, bool instantaneous, NonlinearOutput o)
        {
            var dn = LayerIndexChange(Grid.T);
            if (dn == null && Populations == null) return a;
            if (dn == null) dn = new Complex[Stack.Layers.Count][];
            int N = Grid.N, c = Array.IndexOf(Grid.T, 0.0);
            if (c < 0) c = N / 2;
            var spec = SpectralTransform.TimeToFreq(a);
            double dw = 2 * Math.PI / (N * Grid.Dt);
            var omegas = Enumerable.Range(0, N).Select(k => OmegaC + (k - N / 2) * dw).ToArray();
            // the stack at the centre of the window: a layer frozen to a constant (the FDTD's stack) gets the constant index of that moment
            var layers = Stack.Layers.ToList(); bool moved = false; var dEps = new Complex[dn.Length][];
            var nAt = new Complex[dn.Length];
            for (int l = 0; l < dn.Length; l++)
            {
                if (dn[l] == null) continue;
                var d0 = dn[l][c];
                var n0 = ThinFilm.ComplexIndex(Stack.Layers[l].Material, OmegaC);
                nAt[l] = n0 + d0;
                if (d0 != Complex.Zero)
                {
                    moved = true;
                    var m = Stack.Layers[l].Material;
                    Material f;
                    if (!ReferenceEquals(m, _timeLayers[l].Material)) { f = Stack.Constant(nAt[l].Real, nAt[l].Imaginary, m.Name); f.N2 = m.N2; }
                    else f = CoatingLayerModulation.FrozenAt(m, 0, ArrivalS);
                    layers[l] = new FilmLayer { Material = f, ThicknessM = Stack.Layers[l].ThicknessM };
                }
                Complex[] de = null;
                for (int k = 0; k < N; k++)
                    if (dn[l][k] != d0) { de = new Complex[N]; for (int j = 0; j < N; j++) de[j] = CoatingLayerModulation.EpsilonChange(nAt[l], dn[l][j] - d0); break; }
                dEps[l] = de;
            }
            double fluence = a.Sum(z => z.Real * z.Real + z.Imaginary * z.Imaginary) * Grid.Dt, sumS = spec.Sum(z => z.Real * z.Real + z.Imaginary * z.Imaginary);
            double staticAbs = 0;
            if (moved) staticAbs = CoatingLayerModulation.StaticChange(Stack.Incident, Stack.Substrate, Stack.Layers, layers, ThetaRad, IsP, omegas, 0, N - 1, OmegaC, 1, spec, null) * (sumS > 0 ? fluence / sumS : 0);
            o.Values["layerChangeAtArrival"] = moved ? dn.Where(x => x != null).Max(x => x[c].Magnitude) : 0;
            Complex[][] popEps = null; bool[] popUsed = null;
            if (Populations != null)
            {
                popUsed = new bool[dn.Length];
                foreach (var pop in Populations) for (int l = 0; l < popUsed.Length; l++) if (pop.Layers[l]) popUsed[l] = true;
            }
            if (!dEps.Any(x => x != null) && popUsed == null)
            {
                o.Values["layerModulationChange"] = 0;
                o.Values["layerModulationAbsorbedFluenceJM2"] = staticAbs;
                o.Values["layerModulationWorkFluenceJM2"] = 0;
                return SpectralTransform.FreqToTime(spec);
            }
            var used = dEps.Select(x => x != null).ToArray();
            if (popUsed != null) for (int l = 0; l < used.Length; l++) used[l] |= popUsed[l];
            var fd = CoatingDepthFields.Solve(Stack.Incident, Stack.Substrate, layers, ThetaRad, IsP, OmegaC, omegas, used);
            if (instantaneous) fd = fd.InstantaneousLimit();
            CoatingLayerModulationResult res;
            if (popUsed == null) res = CoatingLayerModulation.Run(fd, spec, omegas, Grid.Dt, dEps);
            else
            {
                foreach (var pop in Populations) pop.Response.ResetTally();
                var tl = new double[Grid.N]; for (int i = 0; i < tl.Length; i++) tl[i] = Grid.T[i] + ArrivalS;
                popEps = CoatingPopulationResponse.DepthEpsilon(fd, spec, null, Grid.T, tl, 1.0, Populations, CoatingPopulationResponse.LayerStartsM(Stack.Layers), "stack");
                if (popEps.All(x => x == null) && !dEps.Any(x => x != null))
                {
                    // no population changes the index at any depth: the field is untouched (the plain reflection, bit for bit)
                    o.Values["layerModulationChange"] = 0; o.Values["layerModulationAbsorbedFluenceJM2"] = staticAbs; o.Values["layerModulationWorkFluenceJM2"] = 0;
                    o.Values["populationChange"] = 0; o.Values["populationAbsorbedFluenceJM2"] = 0;
                    return moved ? SpectralTransform.FreqToTime(spec) : a;
                }
                var pe = popEps; var le = dEps;
                res = CoatingLayerModulation.Run(fd, spec, omegas, Grid.Dt, j =>
                {
                    var a1 = le[fd.Layer[j]]; var a2 = pe[j];
                    if (a1 == null) return a2;
                    if (a2 == null) return a1;
                    var sum = new Complex[a1.Length]; for (int i = 0; i < sum.Length; i++) sum[i] = a1[i] + a2[i];
                    return sum;
                }, null);
                foreach (var pop in Populations) { var vals = new Dictionary<string, double>(); pop.Response.Report(vals); foreach (var kv in vals) o.Values[kv.Key] = kv.Value; foreach (var w in pop.Response.RunWarnings) if (!Warnings.Contains(w)) Warnings.Add(w); }
                o.Values["populationChange"] = res.FirstOrderSize;
                o.Values["populationAbsorbedFluenceJM2"] = res.AbsorbedJ;
            }
            o.Values["layerModulationChange"] = res.FirstOrderSize;
            o.Values["layerModulationAbsorbedFluenceJM2"] = res.AbsorbedJ + staticAbs;
            o.Values["layerModulationWorkFluenceJM2"] = res.WorkJ;
            if (res.FirstOrderSize > CoatingNonlinearSegment.LayerChangeWarnSize)
                Warnings.Add(string.Format(CultureInfo.InvariantCulture, "{0}: the time-varying layer index changes the reflected field by {1:G2} of its value across the pulse; the term is first order in that change: compare with Levels 2 and 3", o.Level, res.FirstOrderSize));
            return res.Temporal;
        }

        internal static List<string> MaterialNames(Stack s) => s.Layers.Select(x => x.Material.Name).ToList();

        private static CarrierSpec ReadCarriers(JsonObject c, Stack s, double omegaC, List<string> notes)
        {
            if (!c.Has("material")) throw new JsonException("carriers needs \"material\" (the layers where the carriers are made: a layer name, a material name or catalogue alias, or a layer index). " + FilmLayerSelector.Describe(s.LayerNames, MaterialNames(s)) + ".");
            string m = c["material"].Kind == JsonKind.String ? c["material"].AsString() : c["material"].ToString();
            string rate = c.GetString("rate", "mpi").ToLowerInvariant();
            if (rate != "mpi" && rate != "keldysh") throw new JsonException("carriers.rate must be \"mpi\" or \"keldysh\".");
            bool keldysh = rate == "keldysh";
            var cs = new CarrierSpec
            {
                Material = m,
                Layer = FilmLayerSelector.Select(s.LayerNames, MaterialNames(s), c["material"], "carriers", "\"material\""),
                SigmaK = keldysh ? c.GetDouble("sigmaK", 0) : c.GetRequiredDouble("sigmaK", "carriers"), NeutralDensityM3 = c.GetRequiredDouble("neutralDensityM3", "carriers"),
                EffectiveMass = c.GetDouble("effectiveMass", 1), CollisionTimeS = c.GetDouble("collisionTimeS", double.PositiveInfinity),
                RecombinationS = c.GetDouble("recombinationS", double.PositiveInfinity), Avalanche = c.GetBool("avalanche", false), Depletion = c.GetBool("depletion", true),
                Keldysh = keldysh
            };
            double k = c.GetRequiredDouble("order", "carriers"); cs.K = (int)Math.Round(k);
            if (cs.K < 1 || Math.Abs(k - cs.K) > 1e-9) throw new JsonException("carriers.order must be a whole number >= 1.");
            if (cs.SigmaK < 0 || !(cs.NeutralDensityM3 > 0) || !(cs.EffectiveMass > 0) || !(cs.CollisionTimeS > 0) || !(cs.RecombinationS > 0)) throw new JsonException("carriers: sigmaK >= 0, neutralDensityM3 > 0, effectiveMass > 0, collisionTimeS > 0 and recombinationS > 0 are required.");
            if (cs.Avalanche && double.IsInfinity(cs.CollisionTimeS)) throw new JsonException("carriers: \"avalanche\" needs \"collisionTimeS\" (the avalanche cross-section comes from the inverse bremsstrahlung)");
            cs.Plasma = new PlasmaResponse { DrudeMassRatio = cs.EffectiveMass, CollisionTimeS = cs.CollisionTimeS, Absorption = true };
            cs.LayerRate = new IIonizationRate[s.Layers.Count]; cs.AvalanchePerJ = new double[s.Layers.Count];
            for (int l = 0; l < s.Layers.Count; l++)
            {
                if (!cs.Layer[l]) continue;
                var mat = s.Layers[l].Material; double n = mat.IndexAt(omegaC);
                if (keldysh)
                {
                    double gap = c.GetDouble("bandGapEv", double.NaN), mass = c.GetDouble("reducedMass", cs.EffectiveMass);
                    string from = "carriers.bandGapEv";
                    if (!c.Has("bandGapEv")) (gap, from) = CoatingFilmLaws.BandGapEv(mat);
                    if (!(gap > 0)) throw new JsonException("carriers.rate \"keldysh\" needs a band gap for layer " + l + " (" + mat.Name + "): give carriers.bandGapEv");
                    if (!(mass > 0)) throw new JsonException("carriers.reducedMass must be > 0");
                    string note = string.Format(CultureInfo.InvariantCulture, "Keldysh rate in {0}: band gap {1:G4} eV from {2}, reduced mass {3:G3}", mat.Name, gap, from, mass);
                    if (!notes.Contains(note)) notes.Add(note);
                    cs.LayerRate[l] = new KeldyshRate(gap, mass, omegaC, cs.NeutralDensityM3, n);
                }
                else cs.LayerRate[l] = new MpiRate(cs.SigmaK, cs.K, cs.K * PlasmaResponse.RateConstants.HbarJS * omegaC / PlasmaResponse.RateConstants.ChargeC);
                if (cs.Avalanche) cs.AvalanchePerJ[l] = cs.Plasma.AvalancheCrossSection(omegaC, n) / cs.LayerRate[l].EnergyJ;
            }
            return cs;
        }

        /// <summary>Linear complex reflection of the stack at absolute frequency w (angle and polarisation of the problem).</summary>
        public Complex R(double w) => R(w, IsP);

        /// <summary>Linear complex reflection of the stack for s or p light.</summary>
        public Complex R(double w, bool isP)
        {
            if (!(w > 0)) return Complex.Zero;
            var r = ThinFilm.Evaluate(w, ThetaRad, ThinFilm.ComplexIndex(Stack.Incident, w), ThinFilm.ComplexIndex(Stack.Substrate, w), Stack.Layers);
            return isP ? r.Rp : r.Rs;
        }

        public double GroupDelayS(double w) { double h = 1e-5 * w; return (R(w + h) / R(w - h)).Phase / (2 * h); }

        private void BuildPulse(JsonObject pulse, JsonObject grid)
        {
            DurationFwhmS = pulse.GetRequiredDouble("durationFwhmFs", "pulse") * 1e-15;
            PeakIntensityWM2 = pulse.GetRequiredDouble("peakIntensityWM2", "pulse");
            double gdd = pulse.GetDouble("gddFs2", 0) * 1e-30;
            string shape = pulse.GetString("shape", "gaussian").ToLowerInvariant();
            if (!(DurationFwhmS > 0) || !(PeakIntensityWM2 >= 0)) throw new JsonException("pulse: durationFwhmFs > 0 and peakIntensityWM2 >= 0 are required.");
            if (shape != "gaussian" && shape != "sech2") throw new JsonException("pulse.shape must be \"gaussian\" or \"sech2\".");
            // lattice: FDTD step = period / ppw; envelope step = Q FDTD steps, at least 0.9 optical period (the envelope band stays inside 0.55 omega_c)
            double period = 2 * Math.PI / OmegaC, dtF = period / PointsPerWavelength;
            double dtWant = Math.Max(DurationFwhmS / 20, 0.9 * period);
            Q = Math.Max(1, (int)Math.Round(dtWant / dtF));
            double dt = Q * dtF;
            if (DurationFwhmS / dt < 4) Warnings.Add("the pulse (" + (DurationFwhmS * 1e15).ToString("G3", CultureInfo.InvariantCulture) + " fs) has fewer than 4 envelope samples per FWHM: it is too short for the envelope grid (one sample per optical period)");
            double stretch = Math.Sqrt(1 + Math.Pow(4 * Math.Log(2) * gdd / (DurationFwhmS * DurationFwhmS), 2));
            // the stack's largest group delay over the band of the transform-limited pulse (TL spectrum above 1e-3 of its peak): the window holds the ring-down
            double bw = shape == "gaussian" ? 4 * Math.Log(2) / DurationFwhmS / 2 * Math.Sqrt(Math.Log(1e3) / Math.Log(2)) : 2 * Math.PI * 0.315 / DurationFwhmS / 2 * 4;
            double gd = 0;
            for (int i = -20; i <= 20; i++)
            {
                double w = OmegaC + bw * i / 20.0;
                if (!(w > 0)) continue;
                // a matched stack (r = 0 up to rounding) has no delay: its phase is noise and would size the window
                if (R(w).Magnitude > 1e-6) gd = Math.Max(gd, Math.Abs(GroupDelayS(w)));
            }
            double window = grid != null && grid.Has("windowFs") ? grid.GetDouble("windowFs", 0) * 1e-15 : 12 * DurationFwhmS * stretch + 8 * gd;
            int n = grid != null && grid.Has("points") ? grid.GetInt("points", 0) : 0;
            if (n <= 0) { n = 64; while (n * dt < window) n *= 2; }
            if (n < 16 || n % 2 != 0) throw new JsonException("grid.points must be even and >= 16 (the FDTD lattice is aligned on the grid's centre).");
            Grid = new EnvelopeGrid(n, dt);
            var a = new Complex[n];
            for (int j = 0; j < n; j++)
            {
                double t = Grid.T[j];
                a[j] = shape == "gaussian" ? Math.Exp(-2 * Math.Log(2) * t * t / (DurationFwhmS * DurationFwhmS)) : 1 / Math.Cosh(t / (DurationFwhmS / 1.7627471740390860));
            }
            if (gdd != 0)
            {
                var s = Grid.Spectrum(a);
                for (int k = 0; k < n; k++) s[k] *= Complex.Exp(Complex.ImaginaryOne * 0.5 * gdd * Grid.Omega[k] * Grid.Omega[k]);
                a = Grid.Time(s);
            }
            double pk = a.Max(z => z.Magnitude * z.Magnitude);
            double scale = Math.Sqrt(PeakIntensityWM2 / pk);
            Incident = a.Select(z => z * scale).ToArray();
            double edge = 0, tot = 0;
            for (int j = 0; j < n; j++) { double v = Incident[j].Magnitude * Incident[j].Magnitude; tot += v; if (j < n / 20 || j >= n - n / 20) edge += v; }
            if (tot > 0 && edge / tot > 1e-6) Warnings.Add("the incident pulse reaches the edges of the window (" + (edge / tot).ToString("G2", CultureInfo.InvariantCulture) + " of the energy in the outer 5 %): widen grid.windowFs");
        }

        /// <summary>chi = max |GD| over the pulse's band / tau_TL, the band's largest |GD| (s), tau_TL (s) and x = bandwidth / omega_c of the incident pulse
        /// (Gaussian-equivalent bandwidth of the rms spectral width; core <see cref="CoatingTimeScale"/>).</summary>
        public (double chi, double gdBandS, double tauTlS, double x) ValidityNumbers()
        {
            var w = Grid.Omega.Select(o => OmegaC + o).ToArray();
            double bw = CoatingTimeScale.EquivalentBandwidth(w, IncidentSpectrum()), tl = CoatingTimeScale.TransformLimitedDuration(bw);
            double gd = CoatingTimeScale.BandMaxGroupDelay(GroupDelayS, OmegaC, bw);
            return (CoatingTimeScale.Chi(gd, tl), gd, tl, bw / OmegaC);
        }

        /// <summary>The linear reflection of an envelope: Time(r(omega_c + Omega) Spectrum(a)).</summary>
        public Complex[] Linear(Complex[] a) => Linear(a, IsP);

        /// <summary>The linear reflection of an envelope for s or p light.</summary>
        public Complex[] Linear(Complex[] a, bool isP)
        {
            var s = Grid.Spectrum(a);
            for (int k = 0; k < s.Length; k++) s[k] *= R(OmegaC + Grid.Omega[k], isP);
            return Grid.Time(s);
        }

        private Complex[] _linOut;
        public Complex[] LinearOutput => _linOut ?? (_linOut = Linear(Incident));

        /// <summary>Spectral intensity |S(Omega)|^2 of the incident envelope (FFT order).</summary>
        public double[] IncidentSpectrum() => Grid.Spectrum(Incident).Select(z => z.Magnitude * z.Magnitude).ToArray();

        /// <summary>
        /// Level 1 (the K8a model, carrier weights of the core <see cref="CoatingNonlinearity"/>): the envelope is multiplied by
        /// exp(i k_c n2Leff(omega_c) I(t)) exp(i k_c (dn_D(rho_1(t)) int eta^K w dz)) exp(-X(t) / 2), then reflected linearly; rho_1 = sigma_K rho_n int I^K dt is the
        /// density at the incident intensity, dn_D the core Drude index, X = K hbar omega_c sigma_K rho_n I^(K-1) int eta^K dz / cos(theta0) the K-photon loss.
        /// The spectral weight n2Leff(omega) / n2Leff(omega_c) and self-steepening of the K8a operator are not applied here (the C# tests run the operator itself).
        /// The K-photon loss is taken from the incident field before r(omega) (reflected fraction R (1 - X) instead of R - X): exact for R near 1, as Level 1 assumes.
        /// </summary>
        public NonlinearOutput Level1()
        {
            if (Populations != null)
                throw new JsonException("a population in a coating layer needs the time-resolved field of the layer: Level 1 (the carrier standing wave) has none. Use Level 1.5, Level 2 (coatings.nonlinear_tmm) or Level 3 (coatings.fdtd), or remove the population.");
            var sw = Stopwatch.StartNew();
            var cl = Carriers?.Layer; int K = Carriers?.K ?? 1;
            var nw = CoatingNonlinearity.Weights(Stack.Incident, Stack.Substrate, Stack.Layers, N2, ThetaRad, IsP, OmegaC, new[] { OmegaC }, cl, K);
            double kc = OmegaC / C, cos0 = Math.Cos(ThetaRad);
            var a = Incident; var b = new Complex[a.Length];
            double rho1 = 0, iPrev = 0, rhoMax = 0;
            double nCar = Carriers != null ? Stack.Layers[Array.IndexOf(cl, true)].Material.IndexAt(OmegaC) : 1;
            for (int j = 0; j < a.Length; j++)
            {
                double I = a[j].Magnitude * a[j].Magnitude;
                Complex phase = kc * nw.N2LeffAtCarrier * I;
                double loss = 0;
                if (Carriers != null)
                {
                    if (j > 0) rho1 += 0.5 * (Carriers.Rate(iPrev) + Carriers.Rate(I)) * Grid.Dt;
                    var d = Carriers.Plasma.Drude(rho1, OmegaC, nCar);
                    phase += kc * new Complex(d.Re, d.Im) * nw.CarrierEtaKPathM;
                    loss = K * PlasmaResponse.RateConstants.HbarJS * OmegaC * Carriers.SigmaK * Carriers.NeutralDensityM3 * Math.Pow(I, K - 1) * nw.CarrierEtaKIntegralM / cos0;
                    rhoMax = Math.Max(rhoMax, rho1);
                }
                iPrev = I;
                b[j] = a[j] * Complex.Exp(Complex.ImaginaryOne * phase) * Math.Exp(-0.5 * loss);
            }
            var o = new NonlinearOutput { Level = "level1" };
            b = LayerModulation(b, true, o);
            o.Reflected = Linear(b);
            o.Values["n2LeffM3PerW"] = nw.N2LeffAtCarrier;
            o.Values["bReportedRad"] = kc * nw.N2LeffAtCarrier * PeakIntensityWM2;
            o.Values["peakEnhancement"] = nw.LayerPeakEnhancement.Max();
            if (Carriers != null)
            {
                o.Values["meanCarrierDensityM3"] = rhoMax * nw.CarrierEtaKIntegralM / nw.CarrierThicknessM;
                o.Values["carrierEtaKIntegralM"] = nw.CarrierEtaKIntegralM;
                o.Values["carrierEtaKPathM"] = nw.CarrierEtaKPathM;
            }
            o.Seconds = sw.Elapsed.TotalSeconds;
            Finish(o);
            return o;
        }

        /// <summary>
        /// Level 1.5 (the default carrier model of the fitting plugin's <c>coating</c> operator): the Kerr phase of <see cref="Level1"/> (carrier standing wave),
        /// then the free carriers from the linear time-resolved internal field at sample depths of the carrier layers, read out at every frequency with that
        /// frequency's field (core <see cref="CoatingCarrierResponse"/>; Drude born at rest, the K-photon loss as a real current), then r(omega).
        /// <paramref name="instantaneous"/>: every bin's field replaced by the carrier standing wave times r(omega) / r(omega_c) (the limit in which it is Level 1).
        /// </summary>
        public NonlinearOutput Level15(bool instantaneous = false, int panelsPerHalfPeriod = 2)
        {
            var sw = Stopwatch.StartNew();
            var cl = Carriers?.Layer; int K = Carriers?.K ?? 1;
            var nw = CoatingNonlinearity.Weights(Stack.Incident, Stack.Substrate, Stack.Layers, N2, ThetaRad, IsP, OmegaC, new[] { OmegaC });
            double kc = OmegaC / C;
            var a = Incident.Select(z => z * Complex.Exp(Complex.ImaginaryOne * kc * nw.N2LeffAtCarrier * z.Magnitude * z.Magnitude)).ToArray();
            var o = new NonlinearOutput { Level = "level1.5" };
            o.Values["n2LeffM3PerW"] = nw.N2LeffAtCarrier;
            if (Carriers != null)
            {
                int N = Grid.N;
                // the engine's centred order: time t_j = (j - N/2) dt (the grid's own), frequency omega_c + (k - N/2) dOmega
                var spec = SpectralTransform.TimeToFreq(a);
                double dw = 2 * Math.PI / (N * Grid.Dt);
                var omegas = Enumerable.Range(0, N).Select(k => OmegaC + (k - N / 2) * dw).ToArray();
                var f = CoatingDepthFields.Solve(Stack.Incident, Stack.Substrate, Stack.Layers, ThetaRad, IsP, OmegaC, omegas, cl, panelsPerHalfPeriod);
                if (instantaneous) f = f.InstantaneousLimit();
                var car = Carriers;
                PlasmaResponse PlasmaFor(double n)
                {
                    var r = new PlasmaResponse { N0 = n, DrudeMassRatio = car.EffectiveMass, CollisionTimeS = car.CollisionTimeS, Absorption = true, Avalanche = false, SkipNegligible = false };
                    r.Channels.Add(new PlasmaResponse.Channel { Name = "layer", Rate = new MpiRate(car.SigmaK, car.K, car.K * PlasmaResponse.RateConstants.HbarJS * OmegaC / PlasmaResponse.RateConstants.ChargeC), DensityM3 = car.NeutralDensityM3 });
                    return r;
                }
                var res = CoatingCarrierResponse.Run(f, spec, omegas, Grid.T, 1.0, l => PlasmaFor(Stack.Layers[l].Material.IndexAt(OmegaC)), true, K);
                a = res.Temporal;
                o.Values["meanCarrierDensityM3"] = res.PeakMeanDensityM3;
                o.Values["peakLocalCarrierDensityM3"] = res.PeakLocalDensityM3;
                o.Values["q"] = res.Q;
                o.Values["carrierChange"] = res.FirstOrderSize;
                o.Values["depthSamples"] = f.Samples;
            }
            a = LayerModulation(a, instantaneous, o);
            o.Reflected = Linear(a);
            o.Seconds = sw.Elapsed.TotalSeconds;
            Finish(o);
            return o;
        }

        /// <summary>B, centroid shift and reflected fraction of an output against its linear reference (<see cref="NonlinearOutput.Reference"/>, default
        /// the transfer-matrix reflection). With two polarisations B is arg(conj(lin) . nl) over the two components at the peak of |lin|^2.</summary>
        public void Finish(NonlinearOutput o)
        {
            var lin = o.Reference ?? (o.Reference = LinearOutput);
            double ein = Incident.Sum(z => z.Magnitude * z.Magnitude);
            double Energy(Complex[] a) => a.Sum(z => z.Magnitude * z.Magnitude);
            if (o.ReflectedP == null)
            {
                o.Values["bRad"] = BAtPeak(o.Reflected, lin);
                o.Values["centroidShiftRadPerS"] = Centroid(o.Reflected) - Centroid(lin);
                o.Values["reflectedFraction"] = Energy(o.Reflected) / ein;
                o.Values["linearReflectedFraction"] = Energy(lin) / ein;
                return;
            }
            var linP = o.ReferenceP;
            int jp = 0; double best = -1;
            for (int j = 0; j < lin.Length; j++)
            {
                double v = lin[j].Magnitude * lin[j].Magnitude + linP[j].Magnitude * linP[j].Magnitude;
                if (v > best) { best = v; jp = j; }
            }
            o.Values["bRad"] = (Complex.Conjugate(lin[jp]) * o.Reflected[jp] + Complex.Conjugate(linP[jp]) * o.ReflectedP[jp]).Phase;
            double eS = Energy(o.Reflected), eP = Energy(o.ReflectedP), lS = Energy(lin), lP = Energy(linP);
            o.Values["centroidShiftRadPerS"] = (eS * Centroid(o.Reflected) + eP * Centroid(o.ReflectedP)) / (eS + eP) - (lS * Centroid(lin) + lP * Centroid(linP)) / (lS + lP);
            o.Values["reflectedFraction"] = (eS + eP) / ein;
            o.Values["linearReflectedFraction"] = (lS + lP) / ein;
        }

        /// <summary>arg(nl / lin) at the peak of |lin|^2: the nonlinear phase at the peak of the reflected pulse.</summary>
        public static double BAtPeak(Complex[] nl, Complex[] lin)
        {
            int jp = 0; for (int j = 1; j < lin.Length; j++) if (lin[j].Magnitude > lin[jp].Magnitude) jp = j;
            return (nl[jp] / lin[jp]).Phase;
        }

        /// <summary>Nonlinear phase arg(nl / lin) where |lin|^2 exceeds 1e-3 of its peak (0 elsewhere), unwrapped from the peak.</summary>
        public static double[] PhaseCurve(Complex[] nl, Complex[] lin)
        {
            double pk = lin.Max(z => z.Magnitude * z.Magnitude);
            var ph = new double[lin.Length];
            for (int j = 0; j < lin.Length; j++) ph[j] = lin[j].Magnitude * lin[j].Magnitude > 1e-3 * pk ? (nl[j] / lin[j]).Phase : 0;
            return ph;
        }

        /// <summary>Spectral centroid offset (rad/s) of an envelope.</summary>
        public double Centroid(Complex[] a)
        {
            var s = Grid.Spectrum(a); double num = 0, den = 0;
            for (int k = 0; k < s.Length; k++) { double v = s[k].Magnitude * s[k].Magnitude; num += v * Grid.Omega[k]; den += v; }
            return den > 0 ? num / den : 0;
        }
    }
}
