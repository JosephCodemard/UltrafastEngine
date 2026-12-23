using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Materials
{
    /// <summary>Laser-induced damage threshold: fluence at a reference pulse duration, scaled as
    /// (tau/tauRef)^exponent (0.5 is the usual rule of thumb for tau &gt; ~10 ps; use ~0.3 or a table below that).</summary>
    public sealed class LidtSpec
    {
        public double FluenceJPerM2 { get; set; }
        public double ReferencePulseDurationS { get; set; } = 10e-9;
        public double ScalingExponent { get; set; } = 0.5;
        public double ReferenceWavelengthM { get; set; } = double.NaN;
        public string Notes { get; set; }

        public double FluenceAt(double pulseDurationS) =>
            FluenceJPerM2 * Math.Pow(Math.Max(pulseDurationS, 1e-16) / ReferencePulseDurationS, ScalingExponent);

        public static LidtSpec FromJson(JsonObject o)
        {
            if (o == null) return null;
            var s = new LidtSpec
            {
                FluenceJPerM2 = o.Has("fluenceJPerCm2") ? o.GetDouble("fluenceJPerCm2", 0) * 1e4 : o.GetRequiredDouble("fluenceJPerM2", "lidt"),
                ReferencePulseDurationS = o.GetDouble("pulseDurationS", 10e-9),
                ScalingExponent = o.GetDouble("scalingExponent", 0.5),
                ReferenceWavelengthM = o.GetDouble("wavelengthM", double.NaN),
                Notes = o.GetString("notes")
            };
            return s;
        }

        public JsonObject ToJson() => new JsonObject().Set("fluenceJPerM2", FluenceJPerM2).Set("pulseDurationS", ReferencePulseDurationS)
            .Set("scalingExponent", ScalingExponent).Set("wavelengthM", ReferenceWavelengthM).Set("notes", Notes);
    }

    /// <summary>
    /// An optical material: linear index (absolute, i.e. vacuum-referenced, after any air-reference
    /// conversion), optional attenuation, and the nonlinear properties Zemax cannot supply (n2, delayed/Raman
    /// response). Every property is individually overridable (see docs/reference/models.md).
    /// </summary>
    public sealed class Material
    {
        public string Name { get; set; }
        public IRefractiveIndex Index { get; set; }
        /// <summary>"vacuum" or "air": what the ORIGINAL index data was referenced to (informational --
        /// <see cref="Index"/> is always absolute).</summary>
        public string IndexReference { get; set; } = "vacuum";
        public IAttenuation Attenuation { get; set; }
        /// <summary>Nonlinear index n2 (m^2/W), Delta n = n2 I.</summary>
        public double N2 { get; set; }
        /// <summary>Cubic anisotropy sigma = (chi1111 - 3 chi1122) / chi1111 of the electronic Kerr response (cubic crystals, e.g. BaF2); 0 = isotropic.</summary>
        public double KerrAnisotropy { get; set; }
        /// <summary>Higher-order Kerr coefficients n4 (m^4/W^2) and n6 (m^6/W^3): Delta n also holds n4 I^2 + n6 I^3. 0: none (no catalogue values).</summary>
        public double N4 { get; set; }
        public double N6 { get; set; }
        /// <summary>The shape of n2 across the spectrum (null: constant); the value at the carrier stays <see cref="N2"/>.</summary>
        public IKerrSpectrum N2Spectrum { get; set; }
        /// <summary>Saturation intensity (W/m^2) of the instantaneous Kerr term; NaN: none.</summary>
        public double KerrSaturationIntensityWPerM2 { get; set; } = double.NaN;
        /// <summary>Delayed (Raman) fraction f_R of the Kerr response.</summary>
        public double RamanFraction { get; set; }
        public IDelayedResponse Raman { get; set; }
        public LidtSpec Lidt { get; set; }
        public bool IsGas { get; set; }
        /// <summary>Orientational (rotational Raman) response of a molecular gas (null otherwise).</summary>
        public Physics.IAnisotropicResponse Rotational { get; set; }
        /// <summary>Gas composition and state (for ionisation / plasma models): species (or "Air"), pressure, temperature.</summary>
        public string GasSpecies { get; set; }
        /// <summary>Mole fractions of a gas mixture (species, fraction), for ionisation and Raman; null for a single gas and for air.</summary>
        public (string Species, double Fraction)[] GasMixture { get; set; }
        public double GasPressureBar { get; set; } = double.NaN;
        public double GasTemperatureK { get; set; } = double.NaN;
        /// <summary>Real-gas number density divided by the ideal-gas one at <see cref="GasPressureBar"/> and <see cref="GasTemperatureK"/>
        /// ("densityModel": "virial"); 1 for the ideal gas (the default).</summary>
        public double GasDensityRatio { get; set; } = 1.0;
        /// <summary>"ideal" or "virial": how the density of the gas was found from its pressure and temperature.</summary>
        public string GasDensityModel { get; set; } = "ideal";
        /// <summary>Warnings found while building the material (for example a virial density beyond its range); the compiler adds them to the run's warnings.</summary>
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>Photo-ionisation data of a solid (band gap etc.), used by the plasma model; null for gases (taken from GasData).</summary>
        public SolidIonizationData Ionization { get; set; }
        public string Notes { get; set; }
        /// <summary>Catalogue quantities this material takes its numbers from, by property ("index", "n2", "raman", "ramanFraction", "kerrAnisotropy",
        /// "rotation:N2", "dephasing:N2", ...). A property the user overrides is removed, so a run reports only the catalogue values it really used.</summary>
        public Dictionary<string, CatalogueQuantity> Used { get; } = new Dictionary<string, CatalogueQuantity>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Provenance of each property (property name -&gt; description + source).</summary>
        public Dictionary<string, (string Value, ModelSource Source, string Origin)> Provenance { get; } =
            new Dictionary<string, (string, ModelSource, string)>(StringComparer.OrdinalIgnoreCase);

        public double IndexAt(double omega)
        {
            var n = new double[1];
            Index.Evaluate(new[] { omega }, n);
            return n[0];
        }

        /// <summary>Group index n_g = n + omega dn/domega at omega (5-point central difference).</summary>
        public double GroupIndexAt(double omega)
        {
            double h = omega * 1e-4;
            var w = new[] { omega - 2 * h, omega - h, omega, omega + h, omega + 2 * h };
            var n = new double[5];
            Index.Evaluate(w, n);
            double dn = (n[0] - 8 * n[1] + 8 * n[3] - n[4]) / (12 * h);
            return n[2] + omega * dn;
        }

        public Material Clone()
        {
            var copy = new Material
            {
                Name = Name, Index = Index, IndexReference = IndexReference, Attenuation = Attenuation, N2 = N2, KerrAnisotropy = KerrAnisotropy, N4 = N4, N6 = N6, KerrSaturationIntensityWPerM2 = KerrSaturationIntensityWPerM2, N2Spectrum = N2Spectrum,
                RamanFraction = RamanFraction, Raman = Raman, Lidt = Lidt, IsGas = IsGas, Notes = Notes,
                Rotational = Rotational, GasSpecies = GasSpecies, GasMixture = GasMixture, GasPressureBar = GasPressureBar, GasTemperatureK = GasTemperatureK, Ionization = Ionization,
                GasDensityRatio = GasDensityRatio, GasDensityModel = GasDensityModel
            };
            copy.Warnings.AddRange(Warnings);
            foreach (var kv in Provenance) copy.Provenance[kv.Key] = kv.Value;
            foreach (var kv in Used) copy.Used[kv.Key] = kv.Value;
            return copy;
        }

        public override string ToString() => Name;
    }

    // ------------------------------------------------------------------------------------ Raman models

    /// <summary>Single damped oscillator h(t) = ((t1^2+t2^2)/(t1 t2^2)) exp(-t/t2) sin(t/t1) (Blow &amp; Wood 1989).
    /// Fused silica: fR = 0.18, t1 = 12.2 fs, t2 = 32 fs.</summary>
    public sealed class DampedOscillatorResponse : IDelayedResponse
    {
        public double Tau1 { get; } public double Tau2 { get; }
        public DampedOscillatorResponse(double tau1, double tau2) { Tau1 = tau1; Tau2 = tau2; }
        public string Description => string.Format(System.Globalization.CultureInfo.InvariantCulture, "damped oscillator (tau1 {0:G3} fs, tau2 {1:G3} fs)", Tau1 * 1e15, Tau2 * 1e15);
        public double[] Evaluate(double[] t)
        {
            double norm = (Tau1 * Tau1 + Tau2 * Tau2) / (Tau1 * Tau2 * Tau2);
            var h = new double[t.Length];
            for (int i = 0; i < t.Length; i++) h[i] = t[i] >= 0 ? norm * Math.Exp(-t[i] / Tau2) * Math.Sin(t[i] / Tau1) : 0.0;
            return h;
        }
    }

    /// <summary>h(t) from an expression in t (s) or a callback; normalised numerically to unit integral on the
    /// grid it is sampled on, and forced causal.</summary>
    /// <summary>
    /// Gives any delayed response a polarisation structure: a fraction b of it (same time shape) is anisotropic,
    /// h_b = b h, h_a = (1 - b) h (see <see cref="IVectorDelayedResponse"/>). b = 0.25 for fused silica (Lin &amp; Agrawal's
    /// fb + fc: the anisotropic share of the Raman response, from the measured depolarisation of the Raman spectrum).
    /// </summary>
    public sealed class AnisotropicSplitResponse : IVectorDelayedResponse
    {
        public IDelayedResponse Inner { get; }
        public double AnisotropicFraction { get; }
        public AnisotropicSplitResponse(IDelayedResponse inner, double anisotropicFraction)
        {
            if (double.IsNaN(anisotropicFraction) || anisotropicFraction < 0 || anisotropicFraction > 1.5) throw new ArgumentException("anisotropicFraction must be between 0 and 1.5 (0 isotropic; 1 purely anisotropic; 1.5 purely orientational, h_a = -h_b/3)");
            Inner = inner; AnisotropicFraction = anisotropicFraction;
        }
        public string Description => Inner.Description + string.Format(System.Globalization.CultureInfo.InvariantCulture, "; anisotropic fraction {0:G3}", AnisotropicFraction);
        public double[] Evaluate(double[] t) => Inner.Evaluate(t);
        public double[] EvaluateAnisotropic(double[] t) { var h = Inner.Evaluate(t); for (int i = 0; i < h.Length; i++) h[i] *= AnisotropicFraction; return h; }
    }

    /// <summary>
    /// Molecular reorientation (liquids such as CS2): h(t) = (exp(-t/decay) - exp(-t/rise)) / (decay - rise), unit integral, a
    /// finite rise (inertia of the molecule) and a diffusive decay (CS2: about 1.6 ps). The response is purely orientational: for a
    /// molecule with an axially symmetric polarisability the Kerr tensor of the orientational part has h_a = -h_b/3, i.e. an
    /// anisotropic fraction b = 3/2 (linear light: all of it; circular light sees a quarter of the linear index change).
    /// </summary>
    public sealed class OrientationalResponse : IVectorDelayedResponse
    {
        public double RiseS { get; }
        public double DecayS { get; }
        public double AnisotropicFraction { get; }
        public OrientationalResponse(double riseS, double decayS, double anisotropicFraction = 1.5)
        {
            if (!(riseS > 0) || !(decayS > riseS)) throw new ArgumentException("orientational response needs 0 < riseS < decayS");
            if (!(anisotropicFraction >= 0 && anisotropicFraction <= 1.5)) throw new ArgumentException("anisotropicFraction must be between 0 and 1.5");
            RiseS = riseS; DecayS = decayS; AnisotropicFraction = anisotropicFraction;
        }
        public string Description => string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "orientational (rise {0:G3} ps, decay {1:G3} ps; anisotropic fraction {2:G3})", RiseS * 1e12, DecayS * 1e12, AnisotropicFraction);
        public double[] Evaluate(double[] t)
        {
            var h = new double[t.Length];
            double k = 1.0 / (DecayS - RiseS);
            for (int i = 0; i < t.Length; i++) h[i] = t[i] >= 0 ? k * (Math.Exp(-t[i] / DecayS) - Math.Exp(-t[i] / RiseS)) : 0.0;
            return h;
        }
        public double[] EvaluateAnisotropic(double[] t) { var h = Evaluate(t); for (int i = 0; i < h.Length; i++) h[i] *= AnisotropicFraction; return h; }
    }

    public sealed class FunctionDelayedResponse : IDelayedResponse
    {
        private readonly Func<double[], double[]> _f; private readonly string _d;
        public FunctionDelayedResponse(string description, Func<double[], double[]> f) { _d = description; _f = f; }
        public string Description => _d;
        public double[] Evaluate(double[] t)
        {
            var h = _f(t);
            double sum = 0, dt = t.Length > 1 ? t[1] - t[0] : 1;
            for (int i = 0; i < t.Length; i++) { if (t[i] < 0) h[i] = 0; sum += h[i] * dt; }
            if (sum != 0) for (int i = 0; i < h.Length; i++) h[i] /= sum;
            return h;
        }
    }

    /// <summary>Data for Keldysh photo-ionisation and plasma in a dielectric (docs/reference/ionization.md).</summary>
    public sealed class SolidIonizationData
    {
        public double BandGapEv;
        /// <summary>Reduced effective mass / electron mass.</summary>
        public double EffectiveMass;
        /// <summary>Density of valence electrons that can be ionised (1/m^3).</summary>
        public double NeutralDensityM3;
        /// <summary>Electron collision time (s) and recombination / trapping time (s).</summary>
        public double CollisionTimeS;
        public double RecombinationTimeS;

        /// <summary>The generic dielectric inputs (catalogue entry "defaults:solidIonization"), used where a run gives some but not all of them.</summary>
        public static CatalogueQuantity DefaultsQuantity => Catalogue.Get("defaults:solidIonization", "default").Q("ionization");

        public SolidIonizationData()
        {
            var q = DefaultsQuantity;
            EffectiveMass = q.Number("effectiveMassRatio"); NeutralDensityM3 = q.Number("neutralDensityM3");
            CollisionTimeS = q.Number("collisionTimeS"); RecombinationTimeS = q.Number("recombinationTimeS");
        }

        /// <summary>The catalogue quantity "ionization" of a solid (null when the material has none).</summary>
        public static CatalogueQuantity CatalogueQuantityOf(string material) => (Catalogue.Find(material, "solid") ?? Catalogue.Find(material, "crystal"))?.TryQ("ionization");

        public static SolidIonizationData For(string material)
        {
            var q = CatalogueQuantityOf(material);
            if (q == null) return null;
            return new SolidIonizationData { BandGapEv = q.Number("bandGapEv"), EffectiveMass = q.Number("effectiveMassRatio"), NeutralDensityM3 = q.Number("neutralDensityM3"),
                CollisionTimeS = q.Number("collisionTimeS"), RecombinationTimeS = q.Number("recombinationTimeS") };
        }
    }
}
