// PopulationPresets.cs -- named population models that are written out as ordinary rate equations
// (docs/reference/ionization.md#population-presets, docs/reference/coatings.md#populations-in-coating-layers).
//
// A population model {"preset": "excitedState" | "trap" | "saturableAbsorber", "params": {...}, "label": ...} stands for a fixed set of states, rates and read-outs of the
// population engine (Physics/UserPopulation.cs); PopulationPresets.Expand returns the same model written as expressions, so a preset and its written-out
// form give the same numbers exactly (the state histories to rounding, tests: CoatingPopulationTests).
//
//   excitedState   a K-photon absorption that makes excited states X which decay radiatively and without light, and absorb again
//                  params: order K (integer >= 1), betaK (W/m^3 per (W/m^2)^K: absorbed power beta_K I^K), tauRadS, tauNonRadS (optional),
//                          sigmaEsaM2 (excited-state absorption cross-section, optional), emissionWavelengthM (optional: re-emission at that wavelength)
//                  dX/dt = beta_K I^K / (K hbar omega0) - X / tau_rad - X / tau_nr;  absorbedPower = beta_K I^K;  Im dn = sigma_esa X / (2 k0);
//                  emission: X / tau_rad photons of h c / lambda_em; stored energy per state: K hbar omega0.
//   trap           carriers (rho of the photo-ionisation, "couplesTo": "plasma") trapped into states T that release them and decay
//                  params: tauTrapS, tMaxM3 (optional: trap saturation), tauReleaseS (optional), tauSlowS (optional), sigmaTM2 (trapped-state
//                          absorption, optional), aTM3 (index change per trapped state, dn = aT T, optional)
//                  d rho/dt += -rho/tau_trap (1 - T/T_max) + T/tau_release;  dT/dt = rho/tau_trap (1 - T/T_max) - T/tau_release - T/tau_slow;
//                  Im dn = sigma_T T / (2 k0)
//   saturableAbsorber  a bulk saturable (or, with sigma_es > sigma_gs, reverse-saturable) absorber, resolved along z and across the beam
//                  params: densityM3 (N_t) or alpha0PerM (N_t = alpha0 / sigma_gs), sigmaGsM2, sigmaEsM2 (optional), sigmaSeM2 (optional),
//                          tauS (optional: recovery time; none = no recovery inside the window)
//                  dX/dt = (sigma_gs (N_t - X) - sigma_se X) I / (hbar omega0) - X / tau;
//                  absorbedPower = (sigma_gs (N_t - X) - sigma_se X + sigma_es X) I;  stored energy per state: hbar omega0.
//
// Main type:
//   static class PopulationPresets
//     static JsonObject Expand(JsonObject model, string origin)    the explicit rate-equation model of a preset (ModelException for an unknown preset or param)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    public static class PopulationPresets
    {
        public static readonly string[] Names = { "excitedState", "trap", "saturableAbsorber" };

        private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        public static JsonObject Expand(JsonObject model, string origin)
        {
            string name = model.GetString("preset", null);
            var p = new Dictionary<string, double>(StringComparer.Ordinal);
            var po = model.GetObject("params");
            if (po != null) foreach (var kv in po) p[kv.Key] = kv.Value.AsDouble();
            foreach (var kv in model)
                if (kv.Key != "preset" && kv.Key != "params" && kv.Key != "label" && kv.Key != "kind" && kv.Key != "persist")
                    throw new ModelException(origin + ": a preset population takes \"preset\", \"params\", \"label\" and \"persist\"; \"" + kv.Key + "\" belongs to a population written out as rate equations.");
            var expanded = Named(model, p, name, origin);
            if (model.Has("persist")) expanded.Set("persist", model["persist"]);
            return expanded;
        }

        private static JsonObject Named(JsonObject model, Dictionary<string, double> p, string name, string origin)
        {
            switch ((name ?? "").ToLowerInvariant())
            {
                case "excitedstate": return ExcitedState(model, p, origin);
                case "trap": return Trap(model, p, origin);
                case "saturableabsorber": return SaturableAbsorber(model, p, origin);
                default: throw new ModelException(origin + ": unknown population preset \"" + name + "\" (presets: " + string.Join(", ", Names) + ").");
            }
        }

        private static void Only(Dictionary<string, double> p, string origin, string preset, params string[] keys)
        {
            foreach (var k in p.Keys)
                if (!keys.Contains(k)) throw new ModelException(origin + ": preset " + preset + " has no param \"" + k + "\" (params: " + string.Join(", ", keys) + ").");
        }

        private static double Need(Dictionary<string, double> p, string key, string origin, string preset, string meaning)
        {
            if (!p.TryGetValue(key, out var v)) throw new ModelException(origin + ": preset " + preset + " needs params." + key + " (" + meaning + ").");
            if (double.IsNaN(v) || double.IsInfinity(v)) throw new ModelException(origin + ": params." + key + " must be a finite number.");
            return v;
        }

        private static double Opt(Dictionary<string, double> p, string key, double fallback, string origin)
        {
            if (!p.TryGetValue(key, out var v)) return fallback;
            if (double.IsNaN(v)) throw new ModelException(origin + ": params." + key + " must be a number.");
            return v;
        }

        private static JsonObject ExcitedState(JsonObject model, Dictionary<string, double> p, string origin)
        {
            Only(p, origin, "excitedState", "order", "betaK", "tauRadS", "tauNonRadS", "sigmaEsaM2", "emissionWavelengthM");
            double k = Need(p, "order", origin, "excitedState", "the number of photons K absorbed together, an integer >= 1");
            if (k < 1 || Math.Abs(k - Math.Round(k)) > 1e-9) throw new ModelException(origin + ": params.order must be an integer >= 1 (the number of photons of the absorption); got " + N(k) + ".");
            double beta = Need(p, "betaK", origin, "excitedState", "absorbed power per volume is betaK I^K, W/m^3 per (W/m^2)^K");
            if (beta < 0) throw new ModelException(origin + ": params.betaK must be >= 0.");
            double tauRad = Need(p, "tauRadS", origin, "excitedState", "radiative lifetime, s");
            double tauNr = Opt(p, "tauNonRadS", double.PositiveInfinity, origin), sigma = Opt(p, "sigmaEsaM2", 0, origin), lamEm = Opt(p, "emissionWavelengthM", 0, origin);
            if (!(tauRad > 0) || !(tauNr > 0)) throw new ModelException(origin + ": tauRadS and tauNonRadS must be > 0 (leave tauNonRadS out for no non-radiative decay).");
            if (sigma < 0) throw new ModelException(origin + ": params.sigmaEsaM2 must be >= 0.");
            if (p.ContainsKey("emissionWavelengthM") && !(lamEm > 0)) throw new ModelException(origin + ": params.emissionWavelengthM must be > 0.");
            string kk = N(Math.Round(k));
            var rate = new StringBuilder("" + N(beta) + "*I^" + kk + "/(" + kk + "*hbar*omega0)");
            if (!double.IsInfinity(tauRad)) rate.Append(" - X/" + N(tauRad));
            if (!double.IsInfinity(tauNr)) rate.Append(" - X/" + N(tauNr));
            var states = new JsonObject().Set("X", new JsonObject().Set("initialM3", 0.0).Set("energyJ", kk + "*hbar*omega0"));
            var o = new JsonObject().Set("kind", "rateEquations").Set("states", states).Set("rates", new JsonObject().Set("X", rate.ToString()))
                .Set("absorbedPower", N(beta) + "*I^" + kk);
            if (sigma > 0) o.Set("indexIm", N(sigma) + "*X/(2*k0)");
            if (lamEm > 0 && !double.IsInfinity(tauRad))
                o.Set("emission", new JsonObject().Set("X", new JsonObject().Set("rate", "X/" + N(tauRad)).Set("photonEnergyJ", "h*c/" + N(lamEm))));
            o.Set("label", model.GetString("label", "excitedState"));
            return o;
        }

        private static JsonObject SaturableAbsorber(JsonObject model, Dictionary<string, double> p, string origin)
        {
            const string S = "saturableAbsorber";
            Only(p, origin, S, "densityM3", "alpha0PerM", "sigmaGsM2", "sigmaEsM2", "sigmaSeM2", "tauS");
            double sgs = Need(p, "sigmaGsM2", origin, S, "the ground-state absorption cross-section, m^2");
            if (!(sgs > 0)) throw new ModelException(origin + ": params.sigmaGsM2 must be > 0.");
            double ses = Opt(p, "sigmaEsM2", 0, origin), sse = Opt(p, "sigmaSeM2", 0, origin), tau = Opt(p, "tauS", double.PositiveInfinity, origin);
            if (!(ses >= 0) || double.IsInfinity(ses)) throw new ModelException(origin + ": params.sigmaEsM2 must be a finite number >= 0.");
            if (!(sse >= 0) || double.IsInfinity(sse)) throw new ModelException(origin + ": params.sigmaSeM2 must be a finite number >= 0.");
            if (!(tau > 0)) throw new ModelException(origin + ": params.tauS must be > 0 (leave it out for no recovery inside the window).");
            bool hasN = p.ContainsKey("densityM3"), hasA = p.ContainsKey("alpha0PerM");
            if (hasN == hasA) throw new ModelException(origin + ": preset saturableAbsorber needs exactly one of params.densityM3 (absorbers per m^3) and params.alpha0PerM (small-signal absorption, 1/m).");
            string key = hasN ? "densityM3" : "alpha0PerM";
            double given = Need(p, key, origin, S, "");
            if (!(given > 0)) throw new ModelException(origin + ": params." + key + " must be > 0.");
            string nt = N(hasN ? given : given / sgs), ground = N(sgs) + "*(" + nt + " - X)", emission = N(sse) + "*X";
            var rate = new StringBuilder("(" + ground + " - " + emission + ")*I/(hbar*omega0)");
            if (!double.IsInfinity(tau)) rate.Append(" - X/" + N(tau));
            var o = new JsonObject().Set("kind", "rateEquations")
                .Set("states", new JsonObject().Set("X", new JsonObject().Set("initialM3", 0.0).Set("energyJ", "hbar*omega0")))
                .Set("rates", new JsonObject().Set("X", rate.ToString()))
                .Set("absorbedPower", "(" + ground + " - " + emission + " + " + N(ses) + "*X)*I");
            o.Set("label", model.GetString("label", S));
            return o;
        }

        private static JsonObject Trap(JsonObject model, Dictionary<string, double> p, string origin)
        {
            Only(p, origin, "trap", "tauTrapS", "tMaxM3", "tauReleaseS", "tauSlowS", "sigmaTM2", "aTM3");
            double tauTrap = Need(p, "tauTrapS", origin, "trap", "the time in which a free carrier is trapped, s");
            double tMax = Opt(p, "tMaxM3", double.PositiveInfinity, origin), tauRel = Opt(p, "tauReleaseS", double.PositiveInfinity, origin), tauSlow = Opt(p, "tauSlowS", double.PositiveInfinity, origin);
            double sigma = Opt(p, "sigmaTM2", 0, origin), aT = Opt(p, "aTM3", 0, origin);
            if (!(tauTrap > 0) || !(tauRel > 0) || !(tauSlow > 0) || !(tMax > 0)) throw new ModelException(origin + ": tauTrapS, tMaxM3, tauReleaseS and tauSlowS must be > 0 (leave an optional one out for none).");
            if (sigma < 0) throw new ModelException(origin + ": params.sigmaTM2 must be >= 0.");
            string trapping = "rho/" + N(tauTrap) + (double.IsInfinity(tMax) ? "" : "*(1 - T/" + N(tMax) + ")");
            var rt = new StringBuilder(trapping);
            if (!double.IsInfinity(tauRel)) rt.Append(" - T/" + N(tauRel));
            if (!double.IsInfinity(tauSlow)) rt.Append(" - T/" + N(tauSlow));
            string rhoRate = "-" + (double.IsInfinity(tMax) ? trapping : "(" + trapping + ")") + (double.IsInfinity(tauRel) ? "" : " + T/" + N(tauRel));
            var o = new JsonObject().Set("kind", "rateEquations").Set("states", new JsonObject().Set("T", new JsonObject().Set("initialM3", 0.0)))
                .Set("rates", new JsonObject().Set("T", rt.ToString()).Set("rho", rhoRate)).Set("couplesTo", "plasma");
            if (aT != 0) o.Set("index", N(aT) + "*T");
            if (sigma > 0) o.Set("indexIm", N(sigma) + "*T/(2*k0)");
            o.Set("label", model.GetString("label", "trap"));
            return o;
        }
    }
}
