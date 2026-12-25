// CoatingsCommands.cs -- the JSON face of the coatings plugin: request in, reply out (units in the key names).
//
// "overrides" (the commands in TakeOverrides): layer rules on the request's stack (Physics/LayerOverrides.cs), target "coating:*"; the reply
// gets one "User override active" line per rule in "warnings".
//   coatings.response            {stack, wavelengthsM, aoiDeg = 0, pol = "both" | "s" | "p", holdKx = false}
//                                -> per polarisation: reflectance, transmittance, absorptance, phaseRad, groupDelayFs, gddFs2, todFs3, reRe/reIm, spPhaseRad
//                                optional "substrateSlab": {thicknessM, back?: {layers | quarterWave design, medium?}}: also per polarisation "incoherent": {reflectance,
//                                transmittance, absorptance, frontReflectance, ..., singlePassTransmission} with the substrate as a thick slab (incoherent sum, SubstrateAnalysis.cs)
// Calculators (CalculatorCommands.cs): coatings.material, .admittance, .ellipsometry, .map, .band_average, .loss_budget, .lidt_ranking.
//   coatings.field_map           {stack, wavelengthM, aoiDeg, pol, pointsPerLayer = 64, incidentPoints = 0}
//                                -> layers[]: material, thicknessM, zM[] (depth from the top), intensityRel[], integralIntensityM, storedEnergyS, absorbedFraction,
//                                   kerrWeightM, peakLocalIntensityRel (the Level 1 Kerr weight int eta w dz per unit n2 and the largest local intensity eta; WP K8b; absent for r = 0)
//   coatings.n2leff              {stack, wavelengthM, wavelengthsM, aoiDeg, pol, n2M2PerW, carriers: {material, order}} -> n2 Leff(lambda), per layer numbers (NonlinearCommands.cs)
//   coatings.penetration         {stack, wavelengthM, aoiDeg, pol} -> per material: storedEnergyFs, effectiveDepthM, intensityWeightedPathM; wignerDelayFs, groupDelayFs
//   coatings.emulate_measurement {stack, wavelengthsM, aoiDeg, pol, instrument: {resolutionM, windowFs, smoothingM}}
//   coatings.causal_complete     {wavelengthsM, reflectance} -> phaseRad, groupDelayFs, gddFs2 (minimum phase by Kramers-Kronig)
//   coatings.to_coating, .from_coating   a stack <-> a core `coating` of kind `stack` (CoatingExchange.cs)
// WP K6 (Design.cs, Tolerances.cs): design generators and tolerances; each design returns {stack, info} with a stack that the commands above read.
//   coatings.bragg               {H, L, pairs, lambda0M, aoiDeg, pol, endWithH = true, incident, substrate}
//   coatings.chirped             {H, L, lambdaStartM, lambdaEndM, layers, law = "linear" | "quadratic", chirpQuadraticFraction = 0.5, matchingPairs = 0, arLayers = 0, arQwot[], aoiDeg, pol, ...}
//   coatings.double_chirped      chirped + {couplingStart = 0.15, couplingEnd = 0.5, couplingProfile = "linear" | "sin2", couplingRampFraction = 1, pair = false, pairSearchRel = 0.03} -> also "partner" when pair
//   coatings.gti                 {H, L, lambda0M, spacerM, topReflectance, backPairs = 16, spacer = "L" | "H", aoiDeg, pol}
//   coatings.monte_carlo         {stack, wavelengthsM, aoiDeg, pol, thicknessErrorRel, thicknessErrorAbsM, indexErrorRel, indexErrorMode = "layer" | "material", n = 1000, seed = 1,
//                                 percentiles = [5, 50, 95], fieldEnhancement = false, resonanceMinFs = 20, enhancementMin = 0.25} -> statistics, deltaMethod, resonances, maxDeviation
// WP K10 (FitStack.cs): coatings.fit_stack {measured {wavelengthsM, reflectance, gddFs2, groupDelayFs}, instrument, family = "chirped" | "free", ...}
//                                -> an ensemble of stacks that reproduce the measurement, each with gamma_c(lambda) = n2 Leff, field enhancement, damage-limiting layer;
//                                   the spread of gamma_c and a gammaTable for the `coating` transform.
// WP K9 (NonlinearValidationCommands.cs): coatings.nonlinear_tmm (Level 2), coatings.fdtd (Level 3), coatings.nonlinear_compare (Levels 1-3 on one request).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public static class CoatingsCommands
    {
        public static readonly string[] Names = { "coatings.response", "coatings.field_map", "coatings.n2leff", "coatings.penetration", "coatings.emulate_measurement", "coatings.causal_complete",
            "coatings.bragg", "coatings.chirped", "coatings.double_chirped", "coatings.gti", "coatings.monte_carlo",
            "coatings.nonlinear_tmm", "coatings.fdtd", "coatings.nonlinear_compare", "coatings.fit_stack",
            "coatings.material", "coatings.admittance", "coatings.ellipsometry", "coatings.map", "coatings.band_average", "coatings.loss_budget", "coatings.lidt_ranking",
            "coatings.to_coating", "coatings.from_coating", "coatings.thermal" };
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        /// <summary>Commands whose "stack" takes the request's "overrides" (layer rules, docs/reference/coatings.md#overriding-layers).</summary>
        public static readonly string[] TakeOverrides = { "coatings.response", "coatings.field_map", "coatings.penetration", "coatings.emulate_measurement", "coatings.n2leff",
            "coatings.monte_carlo", "coatings.nonlinear_tmm", "coatings.fdtd", "coatings.nonlinear_compare", "coatings.admittance", "coatings.ellipsometry", "coatings.map",
            "coatings.band_average", "coatings.loss_budget", "coatings.lidt_ranking", "coatings.thermal" };

        public static JsonObject Run(string name, JsonObject req)
        {
            var ov = req.GetArray("overrides");
            if (ov == null || ov.Count == 0) return RunCore(name, req);
            if (!TakeOverrides.Contains(name))
                throw new JsonException(name + ": \"overrides\" is not read by this command. Commands that take layer overrides: " + string.Join(", ", TakeOverrides) + ".");
            var reply = RunCore(name, req);
            // one "user override active" line per rule (as in a run's warnings)
            var rules = OverrideSet.Parse(ov, Models.ModelSource.RunOverride, "request");
            var w = reply.GetArray("warnings") ?? new JsonArray();
            foreach (var r in rules)
                w.Add("User override active: " + r.Target + " / " + r.Property + " (" + Models.OverrideRule.ModeName(r.Mode) + ", " + r.Origin + ") on layer " + r.Layer.ToJson(false) + ".");
            reply.Set("warnings", w);
            return reply;
        }

        private static JsonObject RunCore(string name, JsonObject req)
        {
            switch (name)
            {
                case "coatings.response": return Response(req);
                case "coatings.field_map": return FieldMap(req);
                case "coatings.n2leff": return NonlinearCommands.N2Leff(req);
                case "coatings.penetration": return Penetration(req);
                case "coatings.emulate_measurement": return Emulate(req);
                case "coatings.causal_complete": return CausalComplete(req);
                case "coatings.to_coating": return CoatingExchange.ToCoating(req);
                case "coatings.from_coating": return CoatingExchange.FromCoating(req);
                case "coatings.bragg": return Design.Bragg(req);
                case "coatings.chirped": return Design.Chirped(req, false);
                case "coatings.double_chirped": return Design.Chirped(req, true);
                case "coatings.gti": return Design.Gti(req);
                case "coatings.monte_carlo": return Tolerances.MonteCarlo(req);
                case "coatings.fit_stack": return FitStack.Run(req);
                case "coatings.thermal": return ThermalCommands.Thermal(req);
                case "coatings.nonlinear_tmm":
                case "coatings.fdtd":
                case "coatings.nonlinear_compare": return NonlinearValidationCommands.Run(name, req);
                case "coatings.material":
                case "coatings.admittance":
                case "coatings.ellipsometry":
                case "coatings.map":
                case "coatings.band_average":
                case "coatings.loss_budget":
                case "coatings.lidt_ranking": return CalculatorCommands.Run(name, req);
                default: throw new JsonException("unknown coatings command " + name);
            }
        }

        private static IEnumerable<(string name, bool p)> Pols(JsonObject req)
        {
            string pol = req.GetString("pol", "both").ToLowerInvariant();
            if (pol == "s" || pol == "both") yield return ("s", false);
            if (pol == "p" || pol == "both") yield return ("p", true);
            if (pol != "s" && pol != "p" && pol != "both") throw new JsonException("pol must be \"s\", \"p\" or \"both\".");
        }

        public static JsonObject Response(JsonObject req)
        {
            var stack = Stack.FromRequest(req);
            var wl = req.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.response needs wavelengthsM (m).");
            double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            bool hold = req.GetBool("holdKx", false);
            var o = new JsonObject().Set("wavelengthsM", JsonValue.FromArray(wl));
            var slab = req.GetObject("substrateSlab") is JsonObject so ? SubstrateSlab.Parse(so, stack) : null;
            foreach (var (pn, p) in Pols(req))
            {
                var pts = wl.Select(l => StackAnalysis.Response(stack, l, th, p, hold)).ToArray();
                var po = new JsonObject()
                    .Set("reflectance", JsonValue.FromArray(pts.Select(x => x.Reflectance)))
                    .Set("transmittance", JsonValue.FromArray(pts.Select(x => x.Transmittance)))
                    .Set("absorptance", JsonValue.FromArray(pts.Select(x => x.Absorptance)))
                    .Set("rRe", JsonValue.FromArray(pts.Select(x => x.R.Real))).Set("rIm", JsonValue.FromArray(pts.Select(x => x.R.Imaginary)))
                    .Set("tRe", JsonValue.FromArray(pts.Select(x => x.T.Real))).Set("tIm", JsonValue.FromArray(pts.Select(x => x.T.Imaginary)))
                    .Set("phaseRad", JsonValue.FromArray(pts.Select(x => x.PhaseRad)))
                    .Set("groupDelayFs", JsonValue.FromArray(pts.Select(x => x.GroupDelayS * 1e15)))
                    .Set("gddFs2", JsonValue.FromArray(pts.Select(x => x.GddS2 * 1e30)))
                    .Set("todFs3", JsonValue.FromArray(pts.Select(x => x.TodS3 * 1e45)));
                if (slab != null)
                {
                    var sp = wl.Select(l => slab.Evaluate(l, th, p)).ToArray();
                    po.Set("incoherent", new JsonObject()
                        .Set("reflectance", JsonValue.FromArray(sp.Select(x => x.Reflectance)))
                        .Set("transmittance", JsonValue.FromArray(sp.Select(x => x.Transmittance)))
                        .Set("absorptance", JsonValue.FromArray(sp.Select(x => x.Absorptance)))
                        .Set("frontReflectance", JsonValue.FromArray(sp.Select(x => x.FrontReflectance)))
                        .Set("frontTransmittance", JsonValue.FromArray(sp.Select(x => x.FrontTransmittance)))
                        .Set("frontReflectanceFromSubstrate", JsonValue.FromArray(sp.Select(x => x.FrontReflectanceFromSubstrate)))
                        .Set("frontTransmittanceFromSubstrate", JsonValue.FromArray(sp.Select(x => x.FrontTransmittanceFromSubstrate)))
                        .Set("backReflectance", JsonValue.FromArray(sp.Select(x => x.BackReflectance)))
                        .Set("backTransmittance", JsonValue.FromArray(sp.Select(x => x.BackTransmittance)))
                        .Set("singlePassTransmission", JsonValue.FromArray(sp.Select(x => x.SinglePassTransmission))));
                }
                o.Set(pn, po);
            }
            if (Pols(req).Count() == 2) o.Set("spPhaseRad", JsonValue.FromArray(wl.Select(l => StackAnalysis.SpPhaseDifference(stack, l, th))));
            return o;
        }

        private static (PolSolution sol, Stack stack, double lambda, string pol) One(JsonObject req)
        {
            var stack = Stack.FromRequest(req);
            double l = req.GetRequiredDouble("wavelengthM", "request");
            double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            string pol = req.GetString("pol", "s").ToLowerInvariant();
            if (pol != "s" && pol != "p") throw new JsonException("pol must be \"s\" or \"p\" for this command.");
            double w = 2 * Math.PI * C / l;
            return (StackAnalysis.Solve(stack, w, StackAnalysis.Xi(stack, w, th), pol == "p"), stack, l, pol);
        }

        public static JsonObject FieldMap(JsonObject req)
        {
            var (sol, stack, l, pol) = One(req);
            int pts = Math.Max(2, req.GetInt("pointsPerLayer", 64));
            int inc = Math.Max(0, req.GetInt("incidentPoints", 0));
            double s0sq = sol.IncidentScale * sol.IncidentScale;
            var layers = new JsonArray(); double z0 = 0;
            var kw = NonlinearCommands.KerrWeights(stack, l, req.GetDouble("aoiDeg", 0) * Math.PI / 180, pol == "p");
            for (int j = 0; j < stack.Layers.Count; j++)
            {
                var f = sol.Layers[j]; double d = f.ThicknessM;
                var z = new double[pts]; var inten = new double[pts];
                for (int i = 0; i < pts; i++)
                {
                    double zz = d * i / (pts - 1);          // depth below the layer top
                    f.EnergyDensityIntegrand(d - zz, out double e2);
                    z[i] = z0 + zz; inten[i] = e2 * s0sq;
                }
                double integral = f.Integral(f.EofB, f.EofC, 0) * s0sq;
                double absorbed = (sol.FluxAtInterface[j] - sol.FluxAtInterface[j + 1]) / sol.IncidentFlux;
                layers.Add(new JsonObject().Set("material", stack.LayerNames[j]).Set("thicknessM", d).Set("topM", z0)
                    .Set("zM", JsonValue.FromArray(z)).Set("intensityRel", JsonValue.FromArray(inten))
                    .Set("integralIntensityM", integral)
                    .Set("storedEnergyFs", StackAnalysis.StoredEnergyOverPower(sol, j) * 1e15)
                    .Set("absorbedFraction", absorbed));
                if (kw.HasValue) layers[j].AsObject().Set("kerrWeightM", kw.Value.kerrWeightM[j]).Set("peakLocalIntensityRel", kw.Value.peakLocal[j]);
                z0 += d;
            }
            var o = new JsonObject().Set("wavelengthM", l).Set("pol", pol).Set("reflectance", sol.Reflectance).Set("transmittance", sol.Transmittance)
                .Set("layers", layers).Set("totalThicknessM", z0);
            if (inc > 0)
            {
                // the incident medium: x = height above the top interface; E = M(x) F_top, evaluated with the layer-0-like decomposition of the incident wave
                double w = sol.Omega; var n0 = stack.Incident.IndexAt(w); double k0 = w / C;
                double cos0 = Math.Sqrt(Math.Max(0, 1 - sol.Xi * sol.Xi / (n0 * n0)));
                double lam = 2 * Math.PI / (k0 * n0 * cos0);
                var zs = new double[inc]; var vals = new double[inc];
                for (int i = 0; i < inc; i++)
                {
                    double x = -lam * i / Math.Max(1, inc - 1);        // negative depth = above the stack, one wavelength of the standing wave
                    // tangential fields from incident (1) and reflected (r) waves: B = e^{i b x'} + r e^{-i b x'} for height x' = -x
                    double h = -x; var beta = k0 * n0 * cos0;
                    var inc1 = Complex.Exp(-Complex.ImaginaryOne * beta * h); var refl = sol.R * Complex.Exp(Complex.ImaginaryOne * beta * h);
                    var B = inc1 + refl; var Cc = sol.Eta0 * (inc1 - refl);
                    double bb = B.Real * B.Real + B.Imaginary * B.Imaginary, cc = Cc.Real * Cc.Real + Cc.Imaginary * Cc.Imaginary;
                    double xi2 = sol.Xi * sol.Xi;
                    double e2 = sol.IsP ? bb + xi2 / Math.Pow(n0, 4) * cc : bb;
                    zs[i] = x; vals[i] = e2 * s0sq;
                }
                o.Set("incident", new JsonObject().Set("zM", JsonValue.FromArray(zs)).Set("intensityRel", JsonValue.FromArray(vals)));
            }
            return o;
        }

        public static JsonObject Penetration(JsonObject req)
        {
            var (sol, stack, l, pol) = One(req);
            double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            double s0sq = sol.IncidentScale * sol.IncidentScale;
            var byMat = new Dictionary<string, double[]>(); var order = new List<string>();   // stored energy (s), int z u dz weight, int n |E|^2 dz, int u dz check
            double z0 = 0, total = 0;
            for (int j = 0; j < stack.Layers.Count; j++)
            {
                var f = sol.Layers[j]; double d = f.ThicknessM;
                double a = f.N * (2 * f.Ng - f.N);
                double wB = a * f.EofB + f.HofB, wC = a * f.EofC + f.HofC;
                double norm = 1.0 / (2 * C * sol.Eta0.Real);
                double u0 = f.Integral(wB, wC, 0) * norm;
                // int_0^d (depth) u dy: depth = z0 + (d - y) with y the height above the bottom
                double u1 = f.Integral(wB, wC, 1) * norm;
                double zU = z0 * u0 + d * u0 - u1;
                double nI = f.N * f.Integral(f.EofB, f.EofC, 0) * s0sq;
                string key = stack.LayerNames[j];
                if (!byMat.TryGetValue(key, out var acc)) { acc = new double[3]; byMat[key] = acc; order.Add(key); }
                acc[0] += u0; acc[1] += zU; acc[2] += nI;
                total += u0; z0 += d;
            }
            double tail = StackAnalysis.SubstrateTailEnergyOverPower(sol);
            var mats = new JsonArray();
            foreach (var k in order)
            {
                var acc = byMat[k];
                mats.Add(new JsonObject().Set("material", k).Set("storedEnergyFs", acc[0] * 1e15).Set("effectiveDepthM", acc[0] > 0 ? acc[1] / acc[0] : 0.0).Set("intensityWeightedPathM", acc[2]));
            }
            double inter = StackAnalysis.IncidentInterferenceEnergyOverPower(stack, sol);
            var resp = StackAnalysis.Response(stack, l, th, pol == "p", req.GetBool("holdKx", false));
            return new JsonObject().Set("wavelengthM", l).Set("pol", pol).Set("materials", mats)
                .Set("storedEnergyFs", total * 1e15).Set("substrateEvanescentEnergyFs", tail * 1e15)
                .Set("incidentInterferenceEnergyFs", inter * 1e15).Set("wignerDelayFs", (total + tail + inter) * 1e15).Set("groupDelayFs", resp.GroupDelayS * 1e15)
                .Set("reflectance", resp.Reflectance).Set("note", "The Wigner relation: for a lossless stack with |r| = 1 the group delay equals (stored energy) / (incident power); with transmission the stored energy is only part of the delay. holdKx = true takes the derivative at fixed transverse wavenumber (needed at oblique incidence).");
        }

        public static JsonObject Emulate(JsonObject req)
        {
            var stack = Stack.FromRequest(req);
            var wl = req.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.emulate_measurement needs wavelengthsM (m).");
            double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            var ins = req.GetObject("instrument") ?? new JsonObject();
            var spec = new MeasurementSpec { ResolutionM = ins.GetDouble("resolutionM", 0), WindowS = ins.GetDouble("windowFs", 0) * 1e-15, SmoothingM = ins.GetDouble("smoothingM", 0) };
            string pol = req.GetString("pol", "s").ToLowerInvariant();
            var res = Measurement.Emulate(stack, th, pol == "p", wl, spec);
            return new JsonObject().Set("wavelengthsM", JsonValue.FromArray(wl)).Set("pol", pol)
                .Set("spectrophotometer", new JsonObject().Set("reflectanceIdeal", JsonValue.FromArray(res.ReflectanceIdeal)).Set("reflectance", JsonValue.FromArray(res.ReflectanceMeasured)).Set("transmittance", JsonValue.FromArray(res.TransmittanceMeasured)))
                .Set("interferometer", new JsonObject()
                    .Set("groupDelayIdealFs", JsonValue.FromArray(res.GdIdealS.Select(v => v * 1e15))).Set("gddIdealFs2", JsonValue.FromArray(res.GddIdealS2.Select(v => v * 1e30)))
                    .Set("groupDelayFs", JsonValue.FromArray(res.GdMeasuredS.Select(v => v * 1e15))).Set("gddFs2", JsonValue.FromArray(res.GddMeasuredS2.Select(v => v * 1e30))));
        }

        public static JsonObject CausalComplete(JsonObject req)
        {
            var wl = req.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.causal_complete needs wavelengthsM (m).");
            var R = req.GetDoubleArray("reflectance") ?? throw new JsonException("coatings.causal_complete needs reflectance (0..1).");
            if (wl.Length != R.Length || wl.Length < 8) throw new JsonException("wavelengthsM and reflectance must have the same length (at least 8 points).");
            var idx = Enumerable.Range(0, wl.Length).OrderBy(i => -wl[i]).ToArray();           // ascending omega
            var wOm = idx.Select(i => 2 * Math.PI * C / wl[i]).ToArray(); var g = idx.Select(i => 0.5 * Math.Log(Math.Max(R[i], 1e-12))).ToArray();
            int n = Math.Max(wl.Length, 2048); double h = (wOm[wOm.Length - 1] - wOm[0]) / (n - 1);
            var u = new double[n]; var gu = new double[n]; int k = 0;
            for (int i = 0; i < n; i++)
            {
                u[i] = wOm[0] + i * h;
                while (k < wOm.Length - 2 && wOm[k + 1] < u[i]) k++;
                double t = (u[i] - wOm[k]) / (wOm[k + 1] - wOm[k]);
                gu[i] = g[k] * (1 - t) + g[k + 1] * t;
            }
            var phi = KramersKronig.MinimumPhase(u, gu);
            var phaseOut = new double[wl.Length]; var gd = new double[wl.Length]; var gdd = new double[wl.Length];
            double step = h;
            for (int i = 0; i < wl.Length; i++)
            {
                double w = 2 * Math.PI * C / wl[i];
                int m = (int)Math.Max(1, Math.Min(n - 2, Math.Round((w - u[0]) / h)));
                phaseOut[i] = Measurement.Interp(u, phi, w);
                gd[i] = (phi[m + 1] - phi[m - 1]) / (2 * step) * 1e15;
                gdd[i] = (phi[m + 1] - 2 * phi[m] + phi[m - 1]) / (step * step) * 1e30;
            }
            return new JsonObject().Set("wavelengthsM", JsonValue.FromArray(wl)).Set("phaseRad", JsonValue.FromArray(phaseOut))
                .Set("groupDelayFs", JsonValue.FromArray(gd)).Set("gddFs2", JsonValue.FromArray(gdd))
                .Set("note", "Minimum-phase completion: assumes |r| = 1 outside the table and no zeros of r in the upper half plane. A real coating may add non-minimum-phase terms (a pure delay or all-pass phase) that no magnitude data can reveal.");
        }
    }
}
