"""The ``environment`` setting from Python: builders (pure Python) and an argon cell through the engine."""
import math

from conftest import requires_engine

from ultrafast import build as b


def test_environment_builders_give_the_documented_keys():
    cell = b.environment_region(elements=["cell*"], gas="Ar", pressure_pa=2e5, name="argon cell")
    assert cell == {"name": "argon cell", "elements": ["cell*"], "gas": "Ar", "pressurePa": 2e5}
    env = b.environment(gas={"N2": 0.8, "O2": 0.2}, pressure_pa=9e4, temperature_k=295.0, dew_point_k=283.15, co2_ppm=420.0, regions=[cell])
    assert env == {"gas": {"N2": 0.8, "O2": 0.2}, "pressurePa": 9e4, "temperatureK": 295.0, "dewPointK": 283.15, "co2Ppm": 420.0, "regions": [cell]}
    assert b.environment(air=b.air(humidity=0.2)) == {"air": {"humidity": 0.2}}      # the old form is unchanged
    assert b.environment_region(z_range_m=(1.0, 3.0), gas="N2")["zRangeM"] == [1.0, 3.0]


@requires_engine
def test_an_argon_cell_delays_the_pulse_by_the_group_delay_of_the_argon():
    import ultrafast as uf
    gaps = [b.gap("a1", 1.0), b.gap("cell1", 1.0), b.gap("cell2", 1.0)]
    spec = b.run_spec(b.pulse(1.03e-6, 100e-15, energy=1e-6))
    plain = uf.run(uf.System.load(b.system("s", gaps)), spec)
    env = b.environment(regions=[b.environment_region(elements=["cell*"], gas="Ar", pressure_pa=2e5)])
    cell = uf.run(uf.System.load(b.system("s", gaps, environment=env)), spec)
    assert any(n.startswith("environment of cell1") for n in cell.summary["notes"])
    # Ar at 2 bar: (n - 1) about 2 * 2.8e-4 = 5.6e-4; air 2.7e-4 (1 bar): over 2 m the delay differs by about 2 m * 3e-4 / c = 2 ps
    d = cell.summary["totals"]["arrivalTimeS"] - plain.summary["totals"]["arrivalTimeS"]
    assert 0.5e-12 < d < 6e-12 and math.isfinite(d)
