// ThermalCommands.cs -- the steady heating of a coated mirror as a JSON command (Python: ultrafast_coatings.thermal). Formulae: the core
// Physics/CoatingThermal.cs (also used by coating.nonlinear.thermal in a run).
//
//   coatings.thermal  {stack, wavelengthM, aoiDeg = 0, pol = "s" | "p", beamRadiusM, averagePowerW | (pulseEnergyJ, repRateHz), extraAbsorbedPowerW = 0,
//                      substrateConductivityWPerMK, substrateThermalExpansionPerK, substratePoissonRatio, substrateThicknessM, substrateRadiusM,
//                      dnDTPerK, filmConductivityWPerMK, heatCapacityJPerM3K (numbers or objects by layer)} ->
//                     absorbed power per layer, temperature rises, the change of R, phase and group delay with each layer at dT0 + its film rise, the thermal lens of dn/dT and the
//                     radius of the thermoelastic bulge. Values not given come from the material catalogue and are listed in "materialValues".
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public static class ThermalCommands
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        public static JsonObject Thermal(JsonObject req)
        {
            const string name = "coatings.thermal";
            var stack = Stack.FromRequest(req);
            var fs = new FilmStack { Incident = stack.Incident, Substrate = stack.Substrate, Layers = stack.Layers, LayerNames = stack.LayerNames };
            double lam = req.GetRequiredDouble("wavelengthM", name), theta = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            string pol = req.GetString("pol", "s").ToLowerInvariant();
            if (pol != "s" && pol != "p") throw new JsonException(name + ": pol must be \"s\" or \"p\".");
            bool p = pol == "p";
            double wb = req.GetRequiredDouble("beamRadiusM", name);
            if (!(wb > 0)) throw new JsonException(name + ": beamRadiusM must be > 0.");
            double average, rep = req.GetDouble("repRateHz", double.NaN);
            if (req.Has("averagePowerW")) average = req.GetDouble("averagePowerW", 0);
            else if (req.Has("pulseEnergyJ") && rep > 0) average = req.GetDouble("pulseEnergyJ", 0) * rep;
            else throw new JsonException(name + ": give averagePowerW, or pulseEnergyJ and repRateHz.");

            var values = new JsonArray();
            var data = CoatingThermalData.Resolve(fs, req, name, (mat, q, v) =>
            {
                var o = new JsonObject().Set("material", mat).Set("quantity", q.Name).Set("value", v).Set("status", q.Status.ToString().ToLowerInvariant()).Set("source", q.Source);
                if (!values.Any(x => x.AsObject().GetString("material", "") == mat && x.AsObject().GetString("quantity", "") == q.Name)) values.Add(o);
            });
            var notes = new List<string> { "steady state on a half-space substrate; absorption in the coating only" };
            var warnings = new List<string>();

            double w0 = 2 * Math.PI * C / lam, xi = fs.Incident.IndexAt(w0) * Math.Sin(theta);
            var absorb = CoatingThermal.LayerAbsorption(fs, w0, xi, p);
            double extra = req.GetDouble("extraAbsorbedPowerW", 0);
            double absorbed = average * absorb.Sum() + extra;
            double kappa = data.SubstrateConductivityWPerMK;
            double dT0 = CoatingThermal.SurfaceRiseK(absorbed, kappa, wb);
            double series = data.FilmResistance(fs) * 2 * absorbed / (Math.PI * wb * wb);
            double pulseFluence = rep > 0 ? 2 * (average / rep) / (Math.PI * wb * wb) : double.NaN;

            var layers = new JsonArray();
            var filmRise = data.FilmRiseK(fs, absorb.Select(x => average * x).ToArray(), extra, wb);
            var dn = new double[fs.Layers.Count]; var dnCurvature = new double[dn.Length];
            for (int l = 0; l < dn.Length; l++)
            {
                double dndt = data.DnDTPerK[l];
                dn[l] = double.IsNaN(dndt) ? 0 : dndt * (dT0 + filmRise[l]);
                // near the axis the substrate rise falls as 1 - r^2 / w^2 and the film rise as 1 - 2 r^2 / w^2
                dnCurvature[l] = double.IsNaN(dndt) ? 0 : dndt * (dT0 + 2 * filmRise[l]);
                var o = new JsonObject().Set("name", fs.LayerNames[l]).Set("thicknessM", fs.Layers[l].ThicknessM).Set("absorbedFraction", absorb[l]).Set("absorbedPowerW", average * absorb[l]).Set("temperatureRiseK", dT0 + filmRise[l]);
                if (!double.IsNaN(dndt)) o.Set("dnDTPerK", dndt);
                // the rise of one pulse, on the beam axis, before any diffusion
                if (rep > 0 && data.HeatCapacityJPerM3K[l] > 0 && fs.Layers[l].ThicknessM > 0)
                    o.Set("perPulseTemperatureRiseK", pulseFluence * absorb[l] / (data.HeatCapacityJPerM3K[l] * fs.Layers[l].ThicknessM));
                layers.Add(o);
            }
            var noDn = fs.LayerNames.Where((_, l) => double.IsNaN(data.DnDTPerK[l])).Distinct().ToList();
            if (noDn.Count > 0) notes.Add("no dn/dT for layer(s) " + string.Join(", ", noDn) + ": their index does not change");
            if (!(data.FilmResistance(fs) > 0)) notes.Add("no film conductivity: no series temperature rise");

            var shifted = CoatingThermal.Shifted(fs, dn);
            SurfaceCoefficients At(double w, IReadOnlyList<FilmLayer> ls)
                => ThinFilm.Evaluate(w, theta, ThinFilm.ComplexIndex(fs.Incident, w), ThinFilm.ComplexIndex(fs.Substrate, w), ls);
            Complex R(double w, IReadOnlyList<FilmLayer> ls) { var c = At(w, ls); return p ? c.Rp : c.Rs; }
            Complex r0 = R(w0, fs.Layers), r1 = R(w0, shifted);
            double h = 1e-5 * w0;
            double GroupDelay(IReadOnlyList<FilmLayer> ls) => (R(w0 + h, ls) / R(w0 - h, ls)).Phase / (2 * h);

            var res = new JsonObject().Set("absorbedPowerW", absorbed).Set("absorptance", absorb.Sum()).Set("layers", layers)
                .Set("surfaceTemperatureRiseK", dT0).Set("filmSeriesTemperatureRiseK", series).Set("peakTemperatureRiseK", dT0 + series)
                .Set("reflectanceBefore", r0.Magnitude * r0.Magnitude).Set("reflectanceAfter", r1.Magnitude * r1.Magnitude);
            if (r0.Magnitude > 1e-6)
                res.Set("phaseChangeRad", (r1 / r0).Phase).Set("groupDelayChangeS", GroupDelay(shifted) - GroupDelay(fs.Layers));

            if (dn.Any(x => x != 0))
            {
                var weights = CoatingNonlinearity.Weights(fs.Incident, fs.Substrate, fs.Layers, new double[dn.Length], theta, p, w0, new[] { w0 }, null, 1);
                double phi0 = w0 / C * dnCurvature.Select((x, l) => x * weights.LayerPathM[l]).Sum();
                if (phi0 != 0) res.Set("thermalLensFocalLengthM", fs.Incident.IndexAt(w0) * w0 / C * wb * wb / (2 * phi0));
            }
            if (data.HasBulgeData && data.SubstrateExpansionPerK != 0 && absorbed > 0)
            {
                res.Set("thermalBulgeRadiusM", CoatingThermal.BulgeRadiusM(wb, absorbed, kappa, data.SubstrateExpansionPerK, data.SubstratePoisson))
                   .Set("bulgeHeightAtBeamRadiusM", CoatingThermal.BulgeHeightM(wb, wb, absorbed, kappa, data.SubstrateExpansionPerK, data.SubstratePoisson));
                var warn = data.HalfSpaceWarning(wb);
                if (warn != null) warnings.Add(warn);
            }
            else if (!data.HasBulgeData) notes.Add("no thermoelastic bulge: give substrateThermalExpansionPerK and substratePoissonRatio");
            return res.Set("materialValues", values).Set("notes", new JsonArray(notes.Select(x => (JsonValue)x).ToArray()))
                .Set("warnings", new JsonArray(warnings.Select(x => (JsonValue)x).ToArray()));
        }
    }
}
