"""Complex-field shaping with a phase-only SLM, end to end (WP D4): the example docs/examples/AdaptiveOptics/complex-field-slm.

A target with amplitude and phase (a Laguerre-Gauss vortex, a Hermite-Gauss pi-step) is written on the `slm` element (256 grey levels) with a Bolduc or a double-phase
hologram, passed through a 4f relay with a Fourier-plane iris, and compared with the target by a matched filter made of engine elements (a cell map carrying the conjugate
of the target, a lens, the on-axis focal fluence; normalised by the same measurement on a field that is exactly the target).
"""
import sys
from pathlib import Path

import numpy as np
import pytest

from conftest import requires_engine

EXAMPLE = Path(__file__).resolve().parents[2] / "docs" / "examples" / "AdaptiveOptics" / "complex-field-slm"
sys.path.insert(0, str(EXAMPLE))
PLUGIN_PY = Path(__file__).resolve().parents[2] / "plugins" / "ao" / "python"
if str(PLUGIN_PY) not in sys.path:
    sys.path.insert(0, str(PLUGIN_PY))

pytestmark = requires_engine


@pytest.fixture(scope="module")
def results():
    import complex_field as ex
    return ex, ex.run()


def test_the_engine_overlap_follows_the_numpy_filtering_of_the_written_hologram(results):
    """Reference: the written hologram (quantised to 256 grey levels, Gaussian illumination) Fourier transformed, the window kept, transformed back, overlapped with the target
    (NumPy, no engine). The engine adds the sampled propagation, the iris edge cells (area fractions, not a hard disc) and the matched-filter measurement, each well below 1 %:
    observed differences 0.000 to 0.002 over six cases; tolerance 0.01 absolute."""
    _, r = results
    for key, v in r.items():
        assert abs(v["engine"] - v["exact"]) < 0.01, (key, v["engine"], v["exact"])


def test_amplitude_and_phase_encodings_deliver_the_target(results):
    """Bolduc (first order of a blazed grating whose depth carries the amplitude) and double phase (two phases on a checkerboard, low-pass filtered) both carry A e^{i phi}.
    Double phase is exact for a locally constant field and the target varies over 0.7 mm = 35 pixels: overlap above 0.999 observed, 0.99 required. Bolduc needs A and phi to be
    constant over one 8-pixel period: 0.997 for the vortex, 0.984 for the pi-step (its amplitude has a kink and the phase jumps at x = 0); 0.97 required."""
    _, r = results
    for name in ("vortex", "pi-step"):
        assert r[(name, "double phase")]["engine"] > 0.99, name
        assert r[(name, "bolduc")]["engine"] > 0.97, name


def test_writing_the_phase_alone_misses_the_amplitude_by_the_analytic_overlap(results):
    """Without the amplitude encoding the field is illumination x e^{i arg T}: its overlap with T is |sum I e^{i arg T} conj(T)|^2 / (sum I^2 sum |T|^2) (closed form, NumPy).
    Vortex: the engine is within 0.01 of it (0.809 against 0.805). Pi-step: within 0.05 (0.689 against 0.652), because the iris also removes the high spatial frequencies of the
    step, which the closed form keeps. Both stay far below the amplitude-encoded 0.97 and above 0.5 (the phase is right, the amplitude is not)."""
    ex, r = results
    for name, tol in (("vortex", 0.01), ("pi-step", 0.05)):
        t = ex.TARGETS[name]
        e = ex.ILLUM * np.exp(1j * np.angle(t))
        direct = abs(np.vdot(t, e)) ** 2 / (np.vdot(e, e).real * np.vdot(t, t).real)
        got = r[(name, "phase only")]["engine"]
        assert abs(got - direct) < tol, (name, got, direct)
        assert 0.5 < got < r[(name, "bolduc")]["engine"] - 0.15
