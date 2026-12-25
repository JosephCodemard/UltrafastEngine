"""Hero figure of the complex-field SLM example (python make_figures.py)."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
import _viz as V
import complex_field as ex
import numpy as np

V.parser().parse_args()
r = ex.run()
c = ex.N // 2
sl = slice(c - 64, c + 64)                                            # +-1.28 mm around the axis
ext = [ex.X[sl][0] * 1e3, ex.X[sl][-1] * 1e3] * 2
f = V.fig(12.5, 5.6)
ax = f.subplots(2, 5)
for row, name in enumerate(ex.TARGETS):
    t = ex.TARGETS[name]
    undo = lambda m: np.roll(m[::-1, ::-1], 1, axis=(0, 1))          # the relay inverts the beam: turn the image back to compare it with the target
    I = np.abs(t) ** 2
    V.image(ax[row, 0], (I / I.max())[sl, sl], "%s: |T|^2" % name, extent=ext, colorbar=False)
    V.image(ax[row, 1], np.where(I > 1e-3 * I.max(), np.angle(t), np.nan)[sl, sl], "target phase", extent=ext, cmap="twilight", vmin=-np.pi, vmax=np.pi, colorbar=False)
    h = np.mod(ex.hologram("bolduc", t)[0], 2 * np.pi)
    V.image(ax[row, 2], h[c - 20:c + 20, c - 20:c + 20], "hologram, 40 x 40 px", cmap="twilight", vmin=0, vmax=2 * np.pi, colorbar=False)
    for col, kind in ((3, "bolduc"), (4, "phase only")):
        d = r[(name, kind)]
        img = undo(d["image"])
        V.image(ax[row, col], (img / img.max())[sl, sl], "%s: overlap %.3f" % (kind, d["engine"]), extent=ext, colorbar=False)
    ax[row, 0].set_ylabel("y (mm)")
for a in ax[1]:
    a.set_xlabel("x (mm)")
V.headline(f, "A phase-only SLM carries amplitude and phase: Bolduc encoding gives overlaps 0.98-1.00; writing the phase alone gives 0.69-0.81")
V.save_hero(f, __file__)
